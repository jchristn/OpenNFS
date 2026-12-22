namespace Test.Shared.Infrastructure
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// A raw TCP connection for hostile-input tests: writes arbitrary bytes and reads back whole RPC records, reporting a
    /// close or a silence instead of throwing.
    /// </summary>
    internal sealed class HardeningRawSocket : IAsyncDisposable
    {
        private readonly TcpClient _Client;
        private readonly NetworkStream _Stream;
        private readonly RpcTcpTransport _Transport;

        private HardeningRawSocket(TcpClient client)
        {
            _Client = client;
            _Stream = client.GetStream();
            _Transport = new RpcTcpTransport(
                _Stream,
                new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30))));
        }

        internal static async Task<HardeningRawSocket> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                client.Dispose();
                throw;
            }

            return new HardeningRawSocket(client);
        }

        internal static byte[] Frame(byte[] payload)
        {
            return RecordMarkingCodec.EncodeMessage(payload, 32768);
        }

        internal static byte[] FragmentHeader(bool last, uint length)
        {
            byte[] header = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(header, (last ? 0x80000000U : 0U) | (length & 0x7FFFFFFFU));
            return header;
        }

        /// <summary>
        /// Writes bytes; returns false when the peer already closed the connection.
        /// </summary>
        internal async Task<bool> TryWriteAsync(byte[] bytes, CancellationToken cancellationToken)
        {
            try
            {
                await _Stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await _Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (SocketException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        /// <summary>
        /// Reads one reply record. Reports the decoded reply, or Closed when
        /// the server closed the connection, or Silent when nothing arrived within <paramref name="timeout"/>.
        /// </summary>
        internal async Task<HardeningReadResult> ReadReplyAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            try
            {
                RpcMessageEnvelope reply = await _Transport.ReceiveAsync(timeoutSource.Token).ConfigureAwait(false);
                return new HardeningReadResult(reply, HardeningReadOutcome.Reply);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Silent);
            }
            catch (TimeoutException)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Silent);
            }
            catch (EndOfStreamException)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Closed);
            }
            catch (IOException)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Closed);
            }
            catch (SocketException)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Closed);
            }
            catch (ObjectDisposedException)
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Closed);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _Stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            _Client.Dispose();
        }
    }
}
