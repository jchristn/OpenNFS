namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// One raw TCP connection for wire-level RPC tests: send calls, read replies, upgrade to TLS, and detect a closed peer.
    /// </summary>
    internal sealed class RawRpcTestConnection : IAsyncDisposable
    {
        private readonly TcpClient _Client;
        private RpcTcpTransport _Transport;

        private RawRpcTestConnection(TcpClient client)
        {
            _Client = client;
            Stream = client.GetStream();
            _Transport = CreateTransport(Stream);
        }

        internal Stream Stream { get; private set; }

        internal static async Task<RawRpcTestConnection> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            return new RawRpcTestConnection(client);
        }

        internal async Task<RpcMessageEnvelope> CallAsync(RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            await _Transport.SendAsync(call, cancellationToken).ConfigureAwait(false);
            return await _Transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        }

        internal Task SendAsync(RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return _Transport.SendAsync(call, cancellationToken);
        }

        internal async Task SendRawRecordAsync(byte[] payload, CancellationToken cancellationToken)
        {
            byte[] framed = RecordMarkingCodec.EncodeMessage(payload, 32768);
            await Stream.WriteAsync(framed, cancellationToken).ConfigureAwait(false);
            await Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        internal async Task UpgradeAsync(SslClientAuthenticationOptions options, CancellationToken cancellationToken)
        {
            SslStream sslStream = new SslStream(Stream, leaveInnerStreamOpen: false);
            await sslStream.AuthenticateAsClientAsync(options, cancellationToken).ConfigureAwait(false);
            Stream = sslStream;
            _Transport = CreateTransport(sslStream);
        }

        /// <summary>
        /// Returns true when the peer closes the connection (or resets it) within <paramref name="timeout"/> without sending
        /// any byte; returns false when a byte arrives or the connection stays open.
        /// </summary>
        internal async Task<bool> WaitForPeerCloseWithoutDataAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            byte[] buffer = new byte[1];
            try
            {
                int read = await Stream.ReadAsync(buffer, timeoutSource.Token).ConfigureAwait(false);
                return read == 0;
            }
            catch (IOException)
            {
                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            _Client.Dispose();
        }

        private static RpcTcpTransport CreateTransport(Stream stream)
        {
            return new RpcTcpTransport(
                stream,
                new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20))));
        }
    }
}
