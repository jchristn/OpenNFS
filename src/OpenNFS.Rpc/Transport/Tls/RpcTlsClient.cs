namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.IO;
    using System.Net.Security;
    using System.Security.Authentication;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Client side of the RPC-with-TLS upgrade (RFC 9289 Section 4.1): sends the AUTH_TLS probe on a fresh connection and,
    /// when the server answers with the STARTTLS verifier, performs the TLS 1.3 handshake on the same connection.
    /// </summary>
    public static class RpcTlsClient
    {
        /// <summary>
        /// Probes the server and upgrades the connection to TLS.
        /// </summary>
        /// <param name="stream">
        /// A freshly connected stream on which no RPC record has been sent yet. The stream is not buffered by this method: the
        /// first bytes after the probe reply are the TLS handshake.
        /// </param>
        /// <param name="program">The RPC program number used for the NULL probe, for example <c>100003</c> for NFS.</param>
        /// <param name="version">The RPC program version used for the NULL probe.</param>
        /// <param name="options">The client TLS options.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The stream to use from now on and the negotiated security.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> or <paramref name="options"/> is null.</exception>
        /// <exception cref="RpcTlsNegotiationException">
        /// Thrown when the server does not offer TLS and <see cref="RpcTlsClientOptions.RequireTls"/> is true, when the
        /// handshake fails, or when the server does not select the <c>sunrpc</c> ALPN identifier it was offered.
        /// </exception>
        /// <exception cref="TimeoutException">Thrown when the probe and handshake exceed <see cref="RpcTlsClientOptions.HandshakeTimeout"/>.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        public static async Task<RpcTlsClientConnection> StartTlsAsync(
            Stream stream,
            uint program,
            uint version,
            RpcTlsClientOptions options,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(options);
            cancellationToken.ThrowIfCancellationRequested();

            using CancellationTokenSource timeoutSource = new CancellationTokenSource(options.HandshakeTimeout);
            using CancellationTokenSource linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

            try
            {
                RpcTcpTransport cleartext = new RpcTcpTransport(
                    stream,
                    new RpcTransportOptions(new RpcTransportTimeouts(options.HandshakeTimeout, options.HandshakeTimeout)));
                uint xid = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);
                await cleartext.SendAsync(RpcTlsProtocol.CreateProbe(xid, program, version), linkedSource.Token).ConfigureAwait(false);
                RpcMessageEnvelope reply = await cleartext.ReceiveAsync(linkedSource.Token).ConfigureAwait(false);

                if (!RpcTlsProtocol.IsStartTlsGranted(reply, xid))
                {
                    if (options.RequireTls)
                    {
                        throw new RpcTlsNegotiationException(
                            "The server did not answer the RPC-with-TLS AUTH_TLS probe with the STARTTLS verifier (RFC 9289 Section 4.1), and TLS is required.");
                    }

                    return new RpcTlsClientConnection(stream, RpcTransportSecurity.Cleartext);
                }

                SslStream sslStream = new SslStream(stream, leaveInnerStreamOpen: false);
                try
                {
                    await sslStream.AuthenticateAsClientAsync(
                        RpcTlsProtocol.CreateClientAuthenticationOptions(options),
                        linkedSource.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is AuthenticationException || exception is IOException)
                {
                    await sslStream.DisposeAsync().ConfigureAwait(false);
                    throw new RpcTlsNegotiationException("The RPC-with-TLS handshake with '" + options.TargetHost + "' failed: " + exception.Message, exception);
                }

                // RFC 9289 Section 5: a server that answers without the sunrpc ALPN identifier is not an RPC-with-TLS peer.
                if (sslStream.NegotiatedApplicationProtocol != RpcTlsProtocol.SunRpcApplicationProtocol)
                {
                    await sslStream.DisposeAsync().ConfigureAwait(false);
                    throw new RpcTlsNegotiationException(
                        "The RPC-with-TLS server '" + options.TargetHost + "' did not select the 'sunrpc' ALPN identifier (RFC 9289 Section 5).");
                }

                return new RpcTlsClientConnection(sslStream, RpcTransportSecurity.FromSslStream(sslStream, isServer: false));
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && timeoutSource.IsCancellationRequested)
            {
                throw new TimeoutException(
                    "The RPC-with-TLS probe and handshake with '" + options.TargetHost + "' exceeded the configured timeout of " + options.HandshakeTimeout + ".",
                    exception);
            }
        }
    }
}
