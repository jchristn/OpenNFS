namespace OpenNFS.Client.Sessions
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Internal;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Wraps a single TCP connection and ONC RPC transport used to send NFSv4.1 COMPOUND requests.
    /// </summary>
    internal sealed class OpenNfsV41ClientConnection : IAsyncDisposable
    {
        private readonly OpenNfsAuthenticationFlavor authenticationFlavor;
        private readonly OpenNfsAuthSysCredentials authSysCredentials;
        private readonly TcpClient tcpClient;
        private readonly Stream stream;
        private readonly RpcTcpTransport transport;
        private readonly SemaphoreSlim sendLock;
        private uint nextXid;
        private bool isDisposed;
        private Exception? faultCause;

        private OpenNfsV41ClientConnection(
            OpenNfsAuthenticationFlavor authenticationFlavor,
            OpenNfsAuthSysCredentials authSysCredentials,
            TcpClient tcpClient,
            Stream stream,
            RpcTcpTransport transport,
            RpcTlsClientOptions? tls,
            RpcTransportSecurity security,
            TimeSpan callTimeout,
            int maximumReplyRecordLength)
        {
            Tls = tls;
            CallTimeout = callTimeout;
            MaximumReplyRecordLength = maximumReplyRecordLength;
            Security = security;
            this.authenticationFlavor = authenticationFlavor;
            this.authSysCredentials = authSysCredentials;
            this.tcpClient = tcpClient;
            this.stream = stream;
            this.transport = transport;
            sendLock = new SemaphoreSlim(1, 1);
            nextXid = 1u;
            LocalEndpoint = (IPEndPoint)tcpClient.Client.LocalEndPoint!;
            RemoteEndpoint = (IPEndPoint)tcpClient.Client.RemoteEndPoint!;
        }

        internal IPEndPoint LocalEndpoint { get; }

        internal IPEndPoint RemoteEndpoint { get; }

        internal OpenNfsAuthenticationFlavor AuthenticationFlavor => authenticationFlavor;

        internal RpcTlsClientOptions? Tls { get; }

        internal RpcTransportSecurity Security { get; }

        internal TimeSpan CallTimeout { get; }

        internal int MaximumReplyRecordLength { get; }

        /// <summary>
        /// Gets a value indicating whether an earlier send or receive failed, leaving the record stream unusable.
        /// </summary>
        internal bool IsFaulted => Volatile.Read(ref faultCause) is not null;

        internal OpenNfsAuthSysCredentials AuthSysCredentials => authSysCredentials;

        internal static async Task<OpenNfsV41ClientConnection> ConnectAsync(
            IPEndPoint endpoint,
            TimeSpan connectTimeout,
            TimeSpan callTimeout,
            OpenNfsAuthenticationFlavor authenticationFlavor,
            OpenNfsAuthSysCredentials authSysCredentials,
            RpcTlsClientOptions? tls,
            int maximumReplyRecordLength,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            ArgumentNullException.ThrowIfNull(authSysCredentials);

            TcpClient tcpClient = new TcpClient(AddressFamily.InterNetwork)
            {
                NoDelay = true,
            };

            using CancellationTokenSource connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(connectTimeout);

            try
            {
                await tcpClient.ConnectAsync(endpoint.Address, endpoint.Port, connectCts.Token).ConfigureAwait(false);
            }
            catch
            {
                tcpClient.Dispose();
                throw;
            }

            Stream stream = tcpClient.GetStream();
            RpcTransportSecurity security = RpcTransportSecurity.Cleartext;
            if (tls is not null)
            {
                try
                {
                    // RFC 9289 Section 4.1: probe with AUTH_TLS, then upgrade the same connection.
                    RpcTlsClientConnection upgraded = await RpcTlsClient.StartTlsAsync(
                        stream,
                        (uint)NFS4_PROGRAM_Program.Program,
                        (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                        tls,
                        cancellationToken).ConfigureAwait(false);
                    stream = upgraded.Stream;
                    security = upgraded.Security;
                }
                catch
                {
                    tcpClient.Dispose();
                    throw;
                }
            }

            RpcTcpTransport transport = new RpcTcpTransport(
                stream,
                OpenNfsSingleCallRpcExchange.CreateTransportOptions(callTimeout, maximumReplyRecordLength));

            return new OpenNfsV41ClientConnection(authenticationFlavor, authSysCredentials, tcpClient, stream, transport, tls, security, callTimeout, maximumReplyRecordLength);
        }

        internal async Task<COMPOUND4res> SendCompoundAsync(COMPOUND4args arguments, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            ThrowIfDisposed();

            XdrWriter argumentsWriter = new XdrWriter();
            arguments.WriteTo(argumentsWriter);

            await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfFaulted();
                uint xid = unchecked(nextXid++);
                RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                    xid: xid,
                    program: (uint)NFS4_PROGRAM_Program.Program,
                    version: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                    procedure: (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND,
                    credential: CreateRpcCredential(authenticationFlavor, authSysCredentials, xid),
                    verifier: RpcAuthenticationCodec.CreateNone(),
                    procedurePayload: argumentsWriter.ToArray());

                RpcMessageEnvelope reply;
                try
                {
                    reply = await OpenNfsSingleCallRpcExchange.ExchangeAsync(
                        transport,
                        request,
                        CallTimeout,
                        "NFSv4.1 COMPOUND",
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // A failed or abandoned exchange can leave part of a record unread; the next call would read it as its
                    // reply, so the connection is closed and refuses further calls.
                    Fault(exception);
                    throw;
                }

                if (reply.Header.body?.rbody?.areply?.reply_data?.stat != accept_stat.SUCCESS)
                {
                    throw new InvalidDataException(
                        "NFSv4.1 COMPOUND reply did not carry an accepted SUCCESS status; received '"
                        + reply.Header.body?.rbody?.areply?.reply_data?.stat?.ToString() + "'.");
                }

                XdrReader reader = new XdrReader(reply.ProcedurePayload);
                COMPOUND4res value = COMPOUND4res.ReadFrom(reader);
                reader.EnsureFullyConsumed();
                return value;
            }
            finally
            {
                sendLock.Release();
            }
        }

        /// <summary>
        /// Forcibly aborts the underlying TCP socket so subsequent transport operations fail with an
        /// <see cref="System.IO.IOException"/> or <see cref="System.Net.Sockets.SocketException"/>.
        /// Test-only hook used to validate auto-reconnect behavior.
        /// </summary>
        internal void AbortForTest()
        {
            try
            {
                tcpClient.Client.Shutdown(SocketShutdown.Both);
            }
            catch (Exception)
            {
            }

            try
            {
                tcpClient.Client.Close(0);
            }
            catch (Exception)
            {
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (isDisposed)
            {
                return;
            }

            isDisposed = true;

            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            tcpClient.Dispose();
            sendLock.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (isDisposed)
            {
                throw new ObjectDisposedException(nameof(OpenNfsV41ClientConnection));
            }
        }

        private void ThrowIfFaulted()
        {
            Exception? cause = Volatile.Read(ref faultCause);
            if (cause is not null)
            {
                throw new IOException("The NFSv4.1 connection was closed after an earlier call failed: " + cause.Message, cause);
            }
        }

        private void Fault(Exception cause)
        {
            if (Interlocked.CompareExchange(ref faultCause, cause, null) is not null)
            {
                return;
            }

            try
            {
                tcpClient.Client.Shutdown(SocketShutdown.Both);
            }
            catch (Exception)
            {
            }

            try
            {
                stream.Dispose();
            }
            catch (Exception)
            {
            }

            tcpClient.Dispose();
        }

        private static opaque_auth CreateRpcCredential(
            OpenNfsAuthenticationFlavor authenticationFlavor,
            OpenNfsAuthSysCredentials authSysCredentials,
            uint xid)
        {
            return authenticationFlavor switch
            {
                OpenNfsAuthenticationFlavor.AuthNone => RpcAuthenticationCodec.CreateNone(),
                OpenNfsAuthenticationFlavor.AuthSys => CreateAuthSysCredential(authSysCredentials, xid),
                OpenNfsAuthenticationFlavor.RpcSecGss => throw new OpenNfsClientProtocolException(
                    "RPCSEC_GSS is not available on the current public OpenNFS client surface. "
                    + "See README.md for the remaining security work.",
                    contextName: nameof(OpenNfsAuthenticationFlavor.RpcSecGss),
                    category: OpenNfsErrorCategory.Unsupported,
                    isRetryable: false,
                    innerException: null),
                _ => throw new OpenNfsClientProtocolException(
                    "The client execution path does not support authentication flavor '"
                    + authenticationFlavor.ToString() + "'.",
                    contextName: nameof(authenticationFlavor),
                    category: OpenNfsErrorCategory.Unsupported,
                    isRetryable: false,
                    innerException: null),
            };
        }

        private static opaque_auth CreateAuthSysCredential(OpenNfsAuthSysCredentials authSysCredentials, uint xid)
        {
            return RpcAuthenticationCodec.CreateSystem(
                new authsys_parms
                {
                    stamp = xid,
                    machinename = authSysCredentials.MachineName,
                    uid = authSysCredentials.UserId,
                    gid = authSysCredentials.GroupId,
                    gids = CopySupplementaryGroupIds(authSysCredentials.SupplementaryGroupIds),
                });
        }

        private static uint[] CopySupplementaryGroupIds(IReadOnlyList<uint> supplementaryGroupIds)
        {
            if (supplementaryGroupIds.Count == 0)
            {
                return Array.Empty<uint>();
            }

            uint[] copy = new uint[supplementaryGroupIds.Count];
            for (int index = 0; index < supplementaryGroupIds.Count; index++)
            {
                copy[index] = supplementaryGroupIds[index];
            }

            return copy;
        }
    }
}
