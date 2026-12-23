namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Implements ONC RPC transport semantics over a stream-oriented TCP channel.
    /// </summary>
    public sealed class RpcTcpTransport : IRpcTransport
    {
        private const int ChunkLength = 64 * 1024;
        private readonly RpcTransportOptions options;
        private readonly Stream stream;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTcpTransport"/> class.
        /// </summary>
        /// <param name="stream">The readable and writable stream backing the transport.</param>
        /// <param name="options">Optional transport configuration.</param>
        public RpcTcpTransport(Stream stream, RpcTransportOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(stream);

            if (!stream.CanRead)
            {
                throw new ArgumentException("The supplied TCP stream must be readable.", nameof(stream));
            }

            if (!stream.CanWrite)
            {
                throw new ArgumentException("The supplied TCP stream must be writable.", nameof(stream));
            }

            this.stream = stream;
            this.options = options ?? new RpcTransportOptions();
        }

        /// <inheritdoc/>
        public RpcTransportProtocol Protocol => RpcTransportProtocol.Tcp;

        /// <inheritdoc/>
        /// <exception cref="RpcRecordLimitException">Thrown when the record exceeds <see cref="RpcTransportOptions.MaximumRecordLength"/>.</exception>
        /// <exception cref="TimeoutException">Thrown when a read exceeds the read timeout or the record exceeds <see cref="RpcTransportOptions.RecordTimeout"/>.</exception>
        public async Task<RpcMessageEnvelope> ReceiveAsync(CancellationToken cancellationToken)
        {
            byte[] record = await ReceiveRecordAsync(cancellationToken).ConfigureAwait(false);
            return RpcMessageCodec.Decode(record);
        }

        internal async Task<byte[]> ReceiveRecordAsync(CancellationToken cancellationToken)
        {
            byte[] headerBytes = new byte[RecordMarkingCodec.HeaderLength];
            byte[]? record = null;
            int recordLength = 0;
            long deadline = 0;
            bool first = true;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ReadExactlyAsync(headerBytes, 0, headerBytes.Length, "record-marking fragment header", first ? 0 : deadline, cancellationToken).ConfigureAwait(false);
                if (first)
                {
                    first = false;
                    deadline = options.RecordTimeout.HasValue
                        ? Environment.TickCount64 + (long)Math.Ceiling(options.RecordTimeout.Value.TotalMilliseconds)
                        : 0;
                }

                RecordMarkingFragmentHeader header = RecordMarkingCodec.ReadHeader(headerBytes);
                long declaredLength = (long)recordLength + header.FragmentLength;
                if (declaredLength > options.MaximumRecordLength)
                {
                    throw new RpcRecordLimitException(declaredLength, options.MaximumRecordLength);
                }

                if (header.FragmentLength != 0)
                {
                    int target = (int)declaredLength;
                    while (recordLength < target)
                    {
                        // Grow the buffer only as data arrives (at most doubling, in chunks of at most ChunkLength), so a
                        // declared fragment length alone never sizes an allocation. Doubling is capped by the record limit,
                        // not by the end of the current fragment, so many tiny fragments cost amortized linear copying.
                        int chunk = Math.Min(ChunkLength, target - recordLength);
                        int needed = recordLength + chunk;
                        if (record is null || record.Length < needed)
                        {
                            int capacity = record is null ? needed : Math.Max(needed, (int)Math.Min(options.MaximumRecordLength, (long)record.Length * 2));
                            byte[] grown = new byte[capacity];
                            if (record is not null)
                            {
                                Buffer.BlockCopy(record, 0, grown, 0, recordLength);
                            }

                            record = grown;
                        }

                        await ReadExactlyAsync(record, recordLength, chunk, "record-marking fragment payload", deadline, cancellationToken).ConfigureAwait(false);
                        recordLength += chunk;
                    }
                }

                if (header.IsLastFragment)
                {
                    break;
                }
            }

            if (record is null)
            {
                return Array.Empty<byte>();
            }

            if (record.Length != recordLength)
            {
                Array.Resize(ref record, recordLength);
            }

            return record;
        }

        /// <inheritdoc/>
        public async Task SendAsync(RpcMessageEnvelope messageEnvelope, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(messageEnvelope);

            byte[] encodedMessage = RpcMessageCodec.Encode(messageEnvelope);
            byte[] framedMessage = RecordMarkingCodec.EncodeMessage(encodedMessage, options.MaximumTcpFragmentPayloadLength);

            await RpcTransportTimeout.ExecuteAsync(
                token => stream.WriteAsync(framedMessage.AsMemory(), token),
                options.Timeouts.WriteTimeout,
                cancellationToken,
                "TCP RPC write").ConfigureAwait(false);

            await RpcTransportTimeout.ExecuteAsync(
                token => new ValueTask(stream.FlushAsync(token)),
                options.Timeouts.WriteTimeout,
                cancellationToken,
                "TCP RPC flush").ConfigureAwait(false);
        }

        private async Task ReadExactlyAsync(byte[] buffer, int start, int count, string subject, long deadline, CancellationToken cancellationToken)
        {
            int offset = start;
            int end = start + count;
            while (offset < end)
            {
                TimeSpan timeout = options.Timeouts.ReadTimeout;
                bool recordDeadline = false;
                if (deadline != 0)
                {
                    long remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0)
                    {
                        throw new TimeoutException("The TCP RPC record was not complete within the record timeout of " + options.RecordTimeout + ".");
                    }

                    if (remaining < timeout.TotalMilliseconds)
                    {
                        timeout = TimeSpan.FromMilliseconds(remaining);
                        recordDeadline = true;
                    }
                }

                int bytesRead;
                try
                {
                    bytesRead = await RpcTransportTimeout.ExecuteAsync(
                        token => stream.ReadAsync(buffer.AsMemory(offset, end - offset), token),
                        timeout,
                        cancellationToken,
                        "TCP RPC " + subject + " read").ConfigureAwait(false);
                }
                catch (TimeoutException exception) when (recordDeadline)
                {
                    throw new TimeoutException("The TCP RPC record was not complete within the record timeout of " + options.RecordTimeout + ".", exception);
                }

                if (bytesRead == 0)
                {
                    throw new EndOfStreamException("The TCP transport closed while reading the " + subject + ".");
                }

                offset += bytesRead;
            }
        }
    }
}
