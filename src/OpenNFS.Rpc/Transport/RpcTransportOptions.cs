namespace OpenNFS.Rpc.Transport
{
    using System;
    using OpenNFS.Rpc.RecordMarking;

    /// <summary>
    /// Defines shared configuration for ONC RPC transport implementations.
    /// </summary>
    public sealed class RpcTransportOptions
    {
        /// <summary>
        /// The default <see cref="MaximumRecordLength"/>: 16 MiB plus 64 KiB (16842752 bytes), enough for the largest
        /// NFSv4.1 I/O size a server can advertise plus the RPC and COMPOUND overhead.
        /// </summary>
        public const int DefaultMaximumRecordLength = (16 * 1024 * 1024) + (64 * 1024);

        private int _MaximumRecordLength = DefaultMaximumRecordLength;
        private TimeSpan? _RecordTimeout;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTransportOptions"/> class.
        /// </summary>
        /// <param name="timeouts">Optional timeout configuration. Defaults to standard RPC transport timeouts.</param>
        /// <param name="maximumTcpFragmentPayloadLength">The maximum TCP record-marking fragment payload length.</param>
        public RpcTransportOptions(
            RpcTransportTimeouts? timeouts = null,
            int maximumTcpFragmentPayloadLength = 32768)
        {
            if (maximumTcpFragmentPayloadLength < 1 || maximumTcpFragmentPayloadLength > RecordMarkingCodec.MaximumFragmentLength)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumTcpFragmentPayloadLength),
                    maximumTcpFragmentPayloadLength,
                    "The maximum TCP fragment payload length must be between 1 and " + RecordMarkingCodec.MaximumFragmentLength + ".");
            }

            Timeouts = timeouts ?? new RpcTransportTimeouts();
            MaximumTcpFragmentPayloadLength = maximumTcpFragmentPayloadLength;
        }

        /// <summary>
        /// Gets the timeout configuration for transport operations.
        /// </summary>
        public RpcTransportTimeouts Timeouts { get; }

        /// <summary>
        /// Gets the maximum TCP record-marking fragment payload length.
        /// </summary>
        public int MaximumTcpFragmentPayloadLength { get; }

        /// <summary>
        /// Gets the largest TCP record (the sum of its record-marking fragments, RFC 5531 Section 11) that
        /// <see cref="RpcTcpTransport.ReceiveAsync"/> accepts, in bytes. A fragment header that would take the record past
        /// this limit fails the receive with <see cref="RpcRecordLimitException"/> before any of its data is buffered, and
        /// fragment data is buffered only as it arrives, so a peer cannot make the receiver allocate memory by declaring a
        /// large fragment length.
        /// Default: <see cref="DefaultMaximumRecordLength"/>. Minimum: 1. Maximum: <see cref="int.MaxValue"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a value below 1.</exception>
        public int MaximumRecordLength
        {
            get => _MaximumRecordLength;
            init
            {
                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(MaximumRecordLength), value, "The maximum record length must be at least 1 byte.");
                }

                _MaximumRecordLength = value;
            }
        }

        /// <summary>
        /// Gets the longest time <see cref="RpcTcpTransport.ReceiveAsync"/> waits for the rest of a record once its first
        /// fragment header has arrived, or null for no whole-record deadline (each read is still bounded by
        /// <see cref="RpcTransportTimeouts.ReadTimeout"/>). Expiry fails the receive with <see cref="TimeoutException"/>.
        /// Default: null.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to zero or a negative value.</exception>
        public TimeSpan? RecordTimeout
        {
            get => _RecordTimeout;
            init
            {
                if (value.HasValue && value.Value <= TimeSpan.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(RecordTimeout), value, "The record timeout must be greater than zero.");
                }

                _RecordTimeout = value;
            }
        }
    }
}
