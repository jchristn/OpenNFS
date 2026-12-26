namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Net;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Serves one accepted TCP connection: reads record-marked RPC calls, applies the RPC-with-TLS rules of RFC 9289
    /// (AUTH_TLS probe, in-place upgrade, required TLS), dispatches each call, and writes the reply.
    /// </summary>
    /// <remarks>
    /// Calls on one connection are served one at a time, which is what makes the in-place upgrade safe: after the STARTTLS
    /// reply is written, the next bytes the client sends are its TLS ClientHello, and no other reply is in flight.
    /// </remarks>
    internal static class RpcTcpServerConnection
    {
        internal static async Task RunAsync(
            TcpClient client,
            RpcServerConnectionOptions options,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(handler);

            RpcConnectionGate? gate = options.ConnectionGate;
            if (gate is not null && !gate.TryEnter())
            {
                // The server already has its maximum number of connections open: close this one at once, before reading
                // anything from it, so a connection flood cannot grow server memory or tasks past the configured bound.
                OpenNfsServerInstrumentation.BeginConnectionScope();
                long refusedTimestamp = OpenNfsServerInstrumentation.ConnectionOpened(options.ListenerName);
                try
                {
                    client.Client.LingerState = new LingerOption(true, 0);
                }
                catch (Exception)
                {
                }

                client.Dispose();
                OpenNfsServerInstrumentation.ConnectionClosed(options.ListenerName, OpenNfsTelemetryNames.ReasonConnectionLimit, refusedTimestamp);
                return;
            }

            try
            {
                await RunAdmittedAsync(client, options, handler, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate?.Exit();
            }
        }

        private static async Task RunAdmittedAsync(
            TcpClient client,
            RpcServerConnectionOptions options,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler,
            CancellationToken cancellationToken)
        {
            using (client)
            using (NetworkStream networkStream = client.GetStream())
            {
                OpenNfsServerInstrumentation.BeginConnectionScope();
                long connectionOpenedTimestamp = OpenNfsServerInstrumentation.ConnectionOpened(options.ListenerName);
                string closeReason = OpenNfsTelemetryNames.ReasonShutdown;
                string? remoteEndpoint = client.Client.RemoteEndPoint?.ToString();
                string connectionIdentity = remoteEndpoint ?? Guid.NewGuid().ToString();
                RpcTransportSecurity security = RpcTransportSecurity.Cleartext;
                RpcTransportSecurity.SetCurrent(security);
                IPEndPoint? remoteIpEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
                IPEndPoint? localIpEndPoint = client.Client.LocalEndPoint as IPEndPoint;
                RpcConnectionInfo connection = new RpcConnectionInfo(RpcTransportProtocol.Tcp, remoteIpEndPoint, localIpEndPoint, security);
                SslStream? sslStream = null;
                RpcServerConnectionChannel? channel = null;
                bool cleartextAudited = false;

                try
                {
                    if (options.ProxyProtocol is not null && options.ProxyProtocol.Trusts(remoteIpEndPoint?.Address))
                    {
                        try
                        {
                            (IPEndPoint? proxiedRemote, IPEndPoint? proxiedLocal) =
                                await RpcProxyProtocolReader.ReadAsync(client.Client, options.ProxyProtocol, cancellationToken).ConfigureAwait(false);
                            if (proxiedRemote is not null)
                            {
                                // From here on the connection is the client's: for the host, for state and in logs.
                                remoteIpEndPoint = proxiedRemote;
                                localIpEndPoint = proxiedLocal;
                                remoteEndpoint = proxiedRemote.ToString();
                                connectionIdentity = remoteEndpoint;
                                connection = new RpcConnectionInfo(RpcTransportProtocol.Tcp, remoteIpEndPoint, localIpEndPoint, security);
                            }
                        }
                        catch (Exception exception) when (exception is EndOfStreamException or SocketException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonClientClosed;
                            return;
                        }
                        catch (Exception exception) when (exception is InvalidDataException or TimeoutException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonProxyHeader;
                            return;
                        }
                    }

                    RpcTcpTransport transport = new RpcTcpTransport(networkStream, options.TransportOptions);
                    channel = new RpcServerConnectionChannel(connectionIdentity, transport);
                    RpcServerConnectionChannel.SetCurrent(channel);

                    while (!cancellationToken.IsCancellationRequested)
                    {
                        RpcMessageEnvelope request;
                        RpcMessageEnvelope? rejection;
                        try
                        {
                            byte[] record = await transport.ReceiveRecordAsync(cancellationToken).ConfigureAwait(false);
                            if (RpcServerConnectionChannel.IsReply(record))
                            {
                                // RFC 8881 2.10.3.1: the client answers a backchannel call on the connection it opened; the
                                // reply goes to the server call waiting for it and is never dispatched as a call.
                                channel.TryCompleteReply(record);
                                continue;
                            }

                            RpcMessageEnvelope? decoded = RpcCallHeaderDecoder.Decode(record, out rejection);
                            request = decoded ?? rejection!;
                        }
                        catch (RpcRecordLimitException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonRecordTooLarge;
                            break;
                        }
                        catch (EndOfStreamException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonClientClosed;
                            break;
                        }
                        catch (IOException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonIoError;
                            break;
                        }
                        catch (TimeoutException exception)
                        {
                            closeReason = exception.Message.Contains("record timeout", StringComparison.Ordinal)
                                ? OpenNfsTelemetryNames.ReasonRecordTimeout
                                : OpenNfsTelemetryNames.ReasonIdleTimeout;
                            break;
                        }
                        catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonProtocolError;
                            break;
                        }

                        if (rejection is not null)
                        {
                            // RFC 5531 Section 9: a call with a bad RPC version or a malformed credential or verifier is
                            // answered with the rejection and never reaches a program.
                            try
                            {
                                await channel.SendAsync(rejection, cancellationToken).ConfigureAwait(false);
                            }
                            catch (IOException)
                            {
                                closeReason = OpenNfsTelemetryNames.ReasonSendFailed;
                                break;
                            }

                            continue;
                        }

                        request = new RpcMessageEnvelope(request.Header, request.ProcedurePayload, remoteEndpoint, connection);

                        RpcMessageEnvelope reply;
                        bool upgradeAfterReply = false;
                        bool isCall = request.Header.body?.mtype == msg_type.CALL && request.Header.body.cbody is not null;

                        if (isCall && RpcTlsProtocol.UsesAuthTls(request))
                        {
                            uint xid = request.Header.xid;
                            if (security.IsTlsProtected || !RpcTlsProtocol.IsWellFormedProbe(request))
                            {
                                // RFC 9289 Section 4.1: AUTH_TLS on any procedure other than NULL, or a probe within an existing
                                // TLS session, is rejected with AUTH_ERROR / AUTH_BADCRED.
                                reply = RpcTlsProtocol.CreateBadCredentialReply(xid);
                            }
                            else if (options.Tls is null)
                            {
                                reply = RpcTlsProtocol.CreateNotOfferedReply(xid);
                                Audit(options, RpcTlsAuditOutcome.NotOffered, remoteEndpoint, security, null);
                            }
                            else
                            {
                                reply = RpcTlsProtocol.CreateStartTlsReply(xid);
                                upgradeAfterReply = true;
                            }
                        }
                        else if (isCall && options.RequireTls && !security.IsTlsProtected)
                        {
                            // The listener requires TLS: refuse every call made before the upgrade (RFC 5531 AUTH_TOOWEAK,
                            // "rejected for security reasons"), leaving the AUTH_TLS probe as the only cleartext exchange.
                            reply = RpcTlsProtocol.CreateTooWeakReply(request.Header.xid);
                            if (!cleartextAudited)
                            {
                                cleartextAudited = true;
                                Audit(options, RpcTlsAuditOutcome.CleartextRefused, remoteEndpoint, security, null);
                            }
                        }
                        else
                        {
                            if (isCall && !security.IsTlsProtected && !cleartextAudited)
                            {
                                cleartextAudited = true;
                                Audit(options, RpcTlsAuditOutcome.Cleartext, remoteEndpoint, security, null);
                            }

                            try
                            {
                                reply = options.RpcSecGss is null
                                    ? await handler(request, connectionIdentity, cancellationToken).ConfigureAwait(false)
                                    : await options.RpcSecGss.DispatchAsync(request, connectionIdentity, handler, cancellationToken).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception)
                            {
                                if (!isCall)
                                {
                                    closeReason = OpenNfsTelemetryNames.ReasonProtocolError;
                                    break;
                                }

                                reply = RpcMessageFactory.CreateAcceptedReply(
                                    xid: request.Header.xid,
                                    status: accept_stat.SYSTEM_ERR);
                            }
                        }

                        if (RpcNoReply.IsNoReply(reply))
                        {
                            // RFC 2203 Section 5.3.3.1 and Section 5.3.3.4: the call is silently discarded.
                            continue;
                        }

                        try
                        {
                            long sendStartTimestamp = Stopwatch.GetTimestamp();
                            await channel.SendAsync(reply, cancellationToken).ConfigureAwait(false);
                            OpenNfsServerInstrumentation.RecordStage(request, OpenNfsTelemetryNames.StageSend, sendStartTimestamp);
                        }
                        catch (IOException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonSendFailed;
                            break;
                        }

                        if (!upgradeAfterReply)
                        {
                            continue;
                        }

                        sslStream = new SslStream(networkStream, leaveInnerStreamOpen: true);
                        try
                        {
                            await AuthenticateAsync(sslStream, options.Tls!, remoteEndpoint, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            // RFC 9289 Section 5.1.1: anything other than a valid handshake after the probe is discarded without
                            // response, and the connection is dropped.
                            Audit(options, RpcTlsAuditOutcome.HandshakeFailed, remoteEndpoint, security, exception);
                            OpenNfsServerInstrumentation.RecordTlsHandshake(options.ListenerName, OpenNfsTelemetryNames.TlsResultFailed);
                            closeReason = OpenNfsTelemetryNames.ReasonTlsHandshakeFailed;
                            break;
                        }

                        security = RpcTransportSecurity.FromSslStream(sslStream, isServer: true);
                        RpcTransportSecurity.SetCurrent(security);
                        connection = new RpcConnectionInfo(RpcTransportProtocol.Tcp, remoteIpEndPoint, localIpEndPoint, security);
                        transport = new RpcTcpTransport(sslStream, options.TransportOptions);
                        channel.ReplaceTransport(transport);
                        Audit(options, RpcTlsAuditOutcome.Established, remoteEndpoint, security, null);
                        OpenNfsServerInstrumentation.RecordTlsHandshake(options.ListenerName, OpenNfsTelemetryNames.TlsResultEstablished);
                    }
                }
                finally
                {
                    channel?.Close();
                    RpcServerConnectionChannel.SetCurrent(null);
                    RpcTransportSecurity.SetCurrent(null);
                    if (sslStream is not null)
                    {
                        await CloseTlsAsync(sslStream, security.IsTlsProtected).ConfigureAwait(false);
                    }

                    OpenNfsServerInstrumentation.ConnectionClosed(options.ListenerName, closeReason, connectionOpenedTimestamp);
                }
            }
        }

        private static async Task AuthenticateAsync(
            SslStream sslStream,
            RpcTlsServerOptions tls,
            string? remoteEndpoint,
            CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeoutSource = new CancellationTokenSource(tls.HandshakeTimeout);
            using CancellationTokenSource linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
            try
            {
                await sslStream.AuthenticateAsServerAsync(
                    RpcTlsProtocol.CreateServerAuthenticationOptions(tls, remoteEndpoint),
                    linkedSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && timeoutSource.IsCancellationRequested)
            {
                throw new TimeoutException("The RPC-with-TLS handshake exceeded the configured timeout of " + tls.HandshakeTimeout + ".", exception);
            }

            if (sslStream.SslProtocol != SslProtocols.Tls13)
            {
                throw new AuthenticationException("The RPC-with-TLS handshake negotiated " + sslStream.SslProtocol + "; RFC 9289 Section 5 requires TLS 1.3.");
            }
        }

        private static async Task CloseTlsAsync(SslStream sslStream, bool established)
        {
            try
            {
                if (established)
                {
                    // RFC 9289 Section 5.1.1: a peer terminates a TLS session by sending a closure alert.
                    using CancellationTokenSource shutdownTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await sslStream.ShutdownAsync().WaitAsync(shutdownTimeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // The peer may already be gone; closing must not fail.
            }

            try
            {
                await sslStream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        private static void Audit(
            RpcServerConnectionOptions options,
            RpcTlsAuditOutcome outcome,
            string? remoteEndpoint,
            RpcTransportSecurity security,
            Exception? exception)
        {
            if (outcome == RpcTlsAuditOutcome.NotOffered)
            {
                OpenNfsServerInstrumentation.RecordTlsHandshake(options.ListenerName, OpenNfsTelemetryNames.TlsResultNotOffered);
            }
            else if (outcome == RpcTlsAuditOutcome.CleartextRefused)
            {
                OpenNfsServerInstrumentation.RecordTlsHandshake(options.ListenerName, OpenNfsTelemetryNames.TlsResultCleartextRefused);
            }

            Action<RpcTlsAuditRecord>? callback = options.Tls?.AuditCallback;
            if (callback is null)
            {
                return;
            }

            try
            {
                callback(new RpcTlsAuditRecord(outcome, options.ListenerName, remoteEndpoint, security, exception));
            }
            catch (Exception)
            {
                // Auditing must never break a connection.
            }
        }
    }
}
