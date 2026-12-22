namespace Test.Shared.Infrastructure
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// One accepted connection of a <see cref="MisbehavingRpcServer"/>: reads record-marked calls (RFC 5531 Section 11) and lets
    /// a test script write well-formed replies, raw bytes, truncated records, or reset the connection.
    /// </summary>
    internal sealed class MisbehavingRpcServerConnection
    {
        private readonly TcpClient _Client;
        private readonly NetworkStream _Stream;
        private readonly TaskCompletionSource<bool> _Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _CallsRead;
        private int _ServerClosed;

        internal MisbehavingRpcServerConnection(int index, TcpClient client)
        {
            Index = index;
            _Client = client;
            _Client.NoDelay = true;
            _Stream = client.GetStream();
        }

        /// <summary>
        /// Gets the zero-based accept order of this connection on its server.
        /// </summary>
        internal int Index { get; }

        /// <summary>
        /// Gets the number of complete calls the script read with <see cref="ReadCallAsync"/> or the drain loop decoded.
        /// </summary>
        internal int CallsRead => Volatile.Read(ref _CallsRead);

        /// <summary>
        /// Gets a task that completes when the connection is known to be closed (the peer closed or reset it, or the script reset it).
        /// </summary>
        internal Task Closed => _Closed.Task;

        internal bool ServerClosed => Volatile.Read(ref _ServerClosed) != 0;

        /// <summary>
        /// Reads one complete record-marked call and decodes it, or returns null when the peer closed the connection first.
        /// </summary>
        internal async Task<RpcMessageEnvelope?> ReadCallAsync(CancellationToken cancellationToken)
        {
            byte[]? record = await ReadRecordAsync(cancellationToken).ConfigureAwait(false);
            if (record is null)
            {
                return null;
            }

            Interlocked.Increment(ref _CallsRead);
            return RpcMessageCodec.Decode(record);
        }

        /// <summary>
        /// Reads one call and fails the script when the peer closed the connection instead.
        /// </summary>
        internal async Task<RpcMessageEnvelope> ReadRequiredCallAsync(CancellationToken cancellationToken)
        {
            RpcMessageEnvelope? call = await ReadCallAsync(cancellationToken).ConfigureAwait(false);
            if (call is null)
            {
                throw new InvalidOperationException("The client closed connection " + Index + " before sending a call.");
            }

            return call;
        }

        /// <summary>
        /// Writes raw bytes as they are, with no record marking.
        /// </summary>
        internal async Task SendRawAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            await _Stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes a single fragment header with the given raw 32-bit value (high bit is the last-fragment flag).
        /// </summary>
        internal Task SendFragmentHeaderAsync(uint rawHeader, CancellationToken cancellationToken)
        {
            byte[] header = new byte[RecordMarkingCodec.HeaderLength];
            BinaryPrimitives.WriteUInt32BigEndian(header, rawHeader);
            return SendRawAsync(header, cancellationToken);
        }

        /// <summary>
        /// Writes a payload as one record (a single last fragment).
        /// </summary>
        internal Task SendRecordAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            byte[] framed = new byte[RecordMarkingCodec.HeaderLength + payload.Length];
            BinaryPrimitives.WriteUInt32BigEndian(framed, 0x80000000U | (uint)payload.Length);
            payload.CopyTo(framed.AsMemory(RecordMarkingCodec.HeaderLength));
            return SendRawAsync(framed, cancellationToken);
        }

        /// <summary>
        /// Encodes and writes an RPC message as one record.
        /// </summary>
        internal Task SendMessageAsync(RpcMessageEnvelope message, CancellationToken cancellationToken)
        {
            return SendRecordAsync(RpcMessageCodec.Encode(message), cancellationToken);
        }

        /// <summary>
        /// Writes an accepted SUCCESS reply for <paramref name="xid"/> carrying <paramref name="payload"/>.
        /// </summary>
        internal Task SendSuccessReplyAsync(uint xid, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            return SendMessageAsync(CreateSuccessReply(xid, payload), cancellationToken);
        }

        /// <summary>
        /// Builds an accepted SUCCESS reply envelope.
        /// </summary>
        internal static RpcMessageEnvelope CreateSuccessReply(uint xid, ReadOnlyMemory<byte> payload)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.SUCCESS, procedurePayload: payload);
        }

        /// <summary>
        /// Resets the connection: SO_LINGER with a zero timeout followed by close sends a TCP RST instead of a FIN.
        /// </summary>
        internal void Reset()
        {
            Interlocked.Exchange(ref _ServerClosed, 1);
            try
            {
                _Client.Client.LingerState = new LingerOption(true, 0);
                _Client.Client.Close();
            }
            catch (Exception)
            {
            }

            _Closed.TrySetResult(true);
        }

        /// <summary>
        /// Closes the connection gracefully (FIN).
        /// </summary>
        internal void CloseGracefully()
        {
            Interlocked.Exchange(ref _ServerClosed, 1);
            try
            {
                _Client.Client.Shutdown(SocketShutdown.Both);
            }
            catch (Exception)
            {
            }

            _Client.Dispose();
            _Closed.TrySetResult(true);
        }

        /// <summary>
        /// Reads and discards everything the peer sends until it closes or resets the connection, then completes <see cref="Closed"/>.
        /// Complete calls seen while draining are counted in <see cref="CallsRead"/>.
        /// </summary>
        internal async Task DrainUntilClosedAsync(CancellationToken cancellationToken)
        {
            if (ServerClosed)
            {
                _Closed.TrySetResult(true);
                return;
            }

            byte[] buffer = new byte[64 * 1024];
            try
            {
                while (true)
                {
                    int read = await _Stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _Closed.TrySetResult(true);
        }

        internal void Dispose()
        {
            try
            {
                _Client.Dispose();
            }
            catch (Exception)
            {
            }
        }

        private async Task<byte[]?> ReadRecordAsync(CancellationToken cancellationToken)
        {
            byte[] header = new byte[RecordMarkingCodec.HeaderLength];
            using MemoryStream record = new MemoryStream();
            while (true)
            {
                if (!await ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false))
                {
                    _Closed.TrySetResult(true);
                    return null;
                }

                uint raw = BinaryPrimitives.ReadUInt32BigEndian(header);
                int length = (int)(raw & 0x7FFFFFFFU);
                if (length > 64 * 1024 * 1024)
                {
                    throw new InvalidDataException("The client sent a fragment of " + length + " bytes, more than the fake server accepts.");
                }

                byte[] fragment = new byte[length];
                if (!await ReadExactlyAsync(fragment, cancellationToken).ConfigureAwait(false))
                {
                    _Closed.TrySetResult(true);
                    return null;
                }

                record.Write(fragment, 0, fragment.Length);
                if ((raw & 0x80000000U) != 0)
                {
                    return record.ToArray();
                }
            }
        }

        private async Task<bool> ReadExactlyAsync(byte[] buffer, CancellationToken cancellationToken)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read;
                try
                {
                    read = await _Stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    return false;
                }

                if (read == 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }
    }
}
