namespace OpenNFS.Rpc.Transport
{
    using System;

    /// <summary>
    /// Per-connection transport limits every OpenNFS TCP listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, NFSv4.1, NFSv4.2 and
    /// the single NFS port) enforces on the ONC RPC record-marking stream (RFC 5531 Section 11). A connection that breaks a
    /// limit is closed without a reply: record marking gives the server no way to answer a record it has not read.
    /// The maximum connection count is <c>OpenNfsServerSettings.MaximumConnections</c>.
    /// </summary>
    /// <remarks>
    /// Instances are mutable until handed to a server; do not change one that a running server uses. Not thread safe.
    /// </remarks>
    public sealed class RpcServerLimits
    {
        /// <summary>
        /// The default <see cref="MaximumRecordLength"/>: 1 MiB of data plus 64 KiB for the RPC header and arguments
        /// (1114112 bytes), enough for the 1 MiB READ and WRITE the servers advertise by default.
        /// </summary>
        public const int DefaultMaximumRecordLength = (1024 * 1024) + RecordOverheadAllowance;

        /// <summary>
        /// The smallest accepted <see cref="MaximumRecordLength"/>, 4096 bytes.
        /// </summary>
        public const int MinimumMaximumRecordLength = 4096;

        /// <summary>
        /// The largest accepted <see cref="MaximumRecordLength"/>, 256 MiB.
        /// </summary>
        public const int MaximumMaximumRecordLength = 256 * 1024 * 1024;

        /// <summary>
        /// The room, 64 KiB, a listener adds on top of its largest advertised READ or WRITE when it raises
        /// <see cref="MaximumRecordLength"/> to fit that size.
        /// </summary>
        public const int RecordOverheadAllowance = 64 * 1024;

        private static readonly TimeSpan _MinimumTimeout = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan _MaximumTimeout = TimeSpan.FromHours(24);

        private int _MaximumRecordLength = DefaultMaximumRecordLength;
        private TimeSpan _RecordTimeout = DefaultRecordTimeout;
        private TimeSpan _IdleTimeout = DefaultIdleTimeout;
        private TimeSpan _WriteTimeout = DefaultWriteTimeout;

        /// <summary>
        /// Initializes limits with the documented defaults.
        /// </summary>
        public RpcServerLimits()
        {
        }

        /// <summary>
        /// Gets the default <see cref="RecordTimeout"/>, two minutes.
        /// </summary>
        public static TimeSpan DefaultRecordTimeout { get; } = TimeSpan.FromMinutes(2);

        /// <summary>
        /// Gets the default <see cref="IdleTimeout"/>, six minutes (the Linux knfsd idle connection age).
        /// </summary>
        public static TimeSpan DefaultIdleTimeout { get; } = TimeSpan.FromMinutes(6);

        /// <summary>
        /// Gets the default <see cref="WriteTimeout"/>, one minute.
        /// </summary>
        public static TimeSpan DefaultWriteTimeout { get; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Gets or sets the largest RPC record (the sum of its fragments) a connection may send, in bytes. A record header
        /// that would take the record past this limit closes the connection before any of its data is buffered, and record
        /// data is buffered only as it arrives, so the memory a connection holds is bounded by this value and by the bytes
        /// the peer actually sent. The NFSv4.1 and NFSv4.2 listeners raise the effective limit to their largest I/O size
        /// plus <see cref="RecordOverheadAllowance"/> when that is larger.
        /// Default: <see cref="DefaultMaximumRecordLength"/>. Minimum: <see cref="MinimumMaximumRecordLength"/>.
        /// Maximum: <see cref="MaximumMaximumRecordLength"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the accepted range.</exception>
        public int MaximumRecordLength
        {
            get => _MaximumRecordLength;
            set
            {
                if (value < MinimumMaximumRecordLength || value > MaximumMaximumRecordLength)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(MaximumRecordLength),
                        value,
                        "The maximum RPC record length must be between " + MinimumMaximumRecordLength + " and " + MaximumMaximumRecordLength + " bytes.");
                }

                _MaximumRecordLength = value;
            }
        }

        /// <summary>
        /// Gets or sets how long a connection may take to deliver one whole record, measured from the first byte of its
        /// first fragment header to the end of its last fragment. A peer that trickles a record more slowly is disconnected,
        /// so a slow sender cannot hold a connection open indefinitely by staying just inside <see cref="IdleTimeout"/>.
        /// Default: <see cref="DefaultRecordTimeout"/>. Minimum: one second. Maximum: 24 hours.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the accepted range.</exception>
        public TimeSpan RecordTimeout
        {
            get => _RecordTimeout;
            set => _RecordTimeout = ValidateTimeout(value, nameof(RecordTimeout));
        }

        /// <summary>
        /// Gets or sets how long a connection may stay silent between records before the server closes it. The NFSv4.1 and
        /// NFSv4.2 listeners use at least four lease periods so that a client renewing its lease keeps its connection.
        /// Default: <see cref="DefaultIdleTimeout"/>. Minimum: one second. Maximum: 24 hours.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the accepted range.</exception>
        public TimeSpan IdleTimeout
        {
            get => _IdleTimeout;
            set => _IdleTimeout = ValidateTimeout(value, nameof(IdleTimeout));
        }

        /// <summary>
        /// Gets or sets how long writing one reply to a connection may take before the server closes it (a peer that stops
        /// reading cannot block a server task forever).
        /// Default: <see cref="DefaultWriteTimeout"/>. Minimum: one second. Maximum: 24 hours.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the accepted range.</exception>
        public TimeSpan WriteTimeout
        {
            get => _WriteTimeout;
            set => _WriteTimeout = ValidateTimeout(value, nameof(WriteTimeout));
        }

        /// <summary>
        /// Creates a copy of these limits.
        /// </summary>
        /// <returns>A new instance with the same values.</returns>
        public RpcServerLimits Clone()
        {
            return new RpcServerLimits
            {
                _MaximumRecordLength = _MaximumRecordLength,
                _RecordTimeout = _RecordTimeout,
                _IdleTimeout = _IdleTimeout,
                _WriteTimeout = _WriteTimeout,
            };
        }

        internal RpcTransportOptions CreateTransportOptions(TimeSpan minimumIdleTimeout, int minimumRecordLength)
        {
            TimeSpan idle = _IdleTimeout > minimumIdleTimeout ? _IdleTimeout : minimumIdleTimeout;
            int recordLength = Math.Min(MaximumMaximumRecordLength, Math.Max(_MaximumRecordLength, minimumRecordLength));
            return new RpcTransportOptions(new RpcTransportTimeouts(idle, _WriteTimeout))
            {
                MaximumRecordLength = recordLength,
                RecordTimeout = _RecordTimeout,
            };
        }

        private static TimeSpan ValidateTimeout(TimeSpan value, string name)
        {
            if (value < _MinimumTimeout || value > _MaximumTimeout)
            {
                throw new ArgumentOutOfRangeException(name, value, "The " + name + " must be between one second and 24 hours.");
            }

            return value;
        }
    }
}
