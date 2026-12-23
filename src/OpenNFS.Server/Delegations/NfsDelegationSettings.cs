namespace OpenNFS.Server.Delegations
{
    using System;

    /// <summary>
    /// Settings for NFSv4 open delegations (RFC 7530 Section 10.4, RFC 8881 Section 10.4): whether the server grants
    /// them, which kinds, how it reaches clients over the callback path, and how long it waits for a recalled delegation.
    /// </summary>
    /// <remarks>
    /// Delegations are off by default. The server grants them when <see cref="Enabled"/> is true, or when the host
    /// registers <see cref="Abstractions.Capabilities.INfsDelegations"/> (which then decides per OPEN). Every grant is
    /// also recorded through <see cref="State.INfsStateStore.TryAddDelegationAsync"/>, so a store can refuse a grant
    /// that conflicts with state held through another instance. See <c>docs/delegations.md</c>.
    /// Values are set with object initializers and validated when set. Reading is thread safe.
    /// </remarks>
    public sealed class NfsDelegationSettings
    {
        /// <summary>Default <see cref="CallbackTimeout"/>: 5 seconds.</summary>
        public static readonly TimeSpan DefaultCallbackTimeout = TimeSpan.FromSeconds(5);

        /// <summary>Smallest accepted <see cref="CallbackTimeout"/>: 100 milliseconds.</summary>
        public static readonly TimeSpan MinimumCallbackTimeout = TimeSpan.FromMilliseconds(100);

        /// <summary>Largest accepted <see cref="CallbackTimeout"/>: 5 minutes.</summary>
        public static readonly TimeSpan MaximumCallbackTimeout = TimeSpan.FromMinutes(5);

        /// <summary>Default <see cref="RecallRetryInterval"/>: 2 seconds.</summary>
        public static readonly TimeSpan DefaultRecallRetryInterval = TimeSpan.FromSeconds(2);

        /// <summary>Smallest accepted <see cref="RecallRetryInterval"/>: 100 milliseconds.</summary>
        public static readonly TimeSpan MinimumRecallRetryInterval = TimeSpan.FromMilliseconds(100);

        /// <summary>Largest accepted <see cref="RecallRetryInterval"/>: 5 minutes.</summary>
        public static readonly TimeSpan MaximumRecallRetryInterval = TimeSpan.FromMinutes(5);

        /// <summary>Largest accepted <see cref="RecallTimeout"/>: 1 day.</summary>
        public static readonly TimeSpan MaximumRecallTimeout = TimeSpan.FromDays(1);

        /// <summary>Default <see cref="RemoteRecallPollInterval"/>: 1 second.</summary>
        public static readonly TimeSpan DefaultRemoteRecallPollInterval = TimeSpan.FromSeconds(1);

        /// <summary>Smallest accepted <see cref="RemoteRecallPollInterval"/>: 50 milliseconds.</summary>
        public static readonly TimeSpan MinimumRemoteRecallPollInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>Largest accepted <see cref="RemoteRecallPollInterval"/>: 5 minutes.</summary>
        public static readonly TimeSpan MaximumRemoteRecallPollInterval = TimeSpan.FromMinutes(5);

        /// <summary>Default <see cref="MaximumDelegations"/>: 10,000.</summary>
        public const int DefaultMaximumDelegations = 10000;

        /// <summary>Default <see cref="MaximumDelegationsPerClient"/>: 1,000.</summary>
        public const int DefaultMaximumDelegationsPerClient = 1000;

        /// <summary>Largest accepted <see cref="MaximumDelegations"/> and <see cref="MaximumDelegationsPerClient"/>: 10,000,000.</summary>
        public const int MaximumDelegationLimit = 10000000;

        private bool _Enabled;
        private bool _AllowReadDelegations = true;
        private bool _AllowWriteDelegations = true;
        private bool _UseCallbackGetAttributes = true;
        private TimeSpan _CallbackTimeout = DefaultCallbackTimeout;
        private TimeSpan _RecallRetryInterval = DefaultRecallRetryInterval;
        private TimeSpan? _RecallTimeout;
        private TimeSpan _RemoteRecallPollInterval = DefaultRemoteRecallPollInterval;
        private int _MaximumDelegations = DefaultMaximumDelegations;
        private int _MaximumDelegationsPerClient = DefaultMaximumDelegationsPerClient;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsDelegationSettings"/> class with the defaults: delegations
        /// off, read and write delegations allowed once enabled, CB_GETATTR used, a 5 second callback timeout, a 2
        /// second recall retry interval, the lease time as recall timeout, and at most 10,000 delegations (1,000 per client).
        /// </summary>
        public NfsDelegationSettings()
        {
        }

        /// <summary>
        /// Gets a value indicating whether the server grants delegations without a host
        /// <see cref="Abstractions.Capabilities.INfsDelegations"/> policy. Default value: false.
        /// </summary>
        public bool Enabled
        {
            get => _Enabled;
            init => _Enabled = value;
        }

        /// <summary>
        /// Gets a value indicating whether OPEN_DELEGATE_READ delegations may be granted. Default value: true.
        /// </summary>
        public bool AllowReadDelegations
        {
            get => _AllowReadDelegations;
            init => _AllowReadDelegations = value;
        }

        /// <summary>
        /// Gets a value indicating whether OPEN_DELEGATE_WRITE delegations may be granted. Default value: true.
        /// </summary>
        public bool AllowWriteDelegations
        {
            get => _AllowWriteDelegations;
            init => _AllowWriteDelegations = value;
        }

        /// <summary>
        /// Gets a value indicating whether a GETATTR of size or change by another client on a file with a write
        /// delegation asks the holder with CB_GETATTR (RFC 7530 Section 10.4.3, RFC 8881 Section 10.4.3). When false, or
        /// when CB_GETATTR fails, the server recalls the delegation instead and answers NFS4ERR_DELAY, which both RFCs
        /// allow. Default value: true.
        /// </summary>
        public bool UseCallbackGetAttributes
        {
            get => _UseCallbackGetAttributes;
            init => _UseCallbackGetAttributes = value;
        }

        /// <summary>
        /// Gets how long the server waits for a reply to one callback (CB_NULL, CB_RECALL, CB_GETATTR, CB_RECALL_ANY),
        /// and for the TCP connection of an NFSv4.0 callback path. A callback that gets no reply in this time marks the
        /// callback path down. Default value: 5 seconds. Minimum value: 100 milliseconds. Maximum value: 5 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan CallbackTimeout
        {
            get => _CallbackTimeout;
            init
            {
                if (value < MinimumCallbackTimeout || value > MaximumCallbackTimeout)
                {
                    throw new ArgumentOutOfRangeException(nameof(CallbackTimeout), value, "The callback timeout must be between 100 milliseconds and 5 minutes.");
                }

                _CallbackTimeout = value;
            }
        }

        /// <summary>
        /// Gets how long the server waits before sending CB_RECALL again when the previous attempt failed (no callback
        /// path, a timeout, or NFS4ERR_BADHANDLE from a client that has not yet seen the delegation, RFC 7530 Section
        /// 10.4.5). Default value: 2 seconds. Minimum value: 100 milliseconds. Maximum value: 5 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan RecallRetryInterval
        {
            get => _RecallRetryInterval;
            init
            {
                if (value < MinimumRecallRetryInterval || value > MaximumRecallRetryInterval)
                {
                    throw new ArgumentOutOfRangeException(nameof(RecallRetryInterval), value, "The recall retry interval must be between 100 milliseconds and 5 minutes.");
                }

                _RecallRetryInterval = value;
            }
        }

        /// <summary>
        /// Gets how long a recalled delegation may stay unreturned before the server revokes it. Null uses the lease
        /// time. A value shorter than the lease time is raised to the lease time: RFC 7530 Section 10.4.6 does not let a
        /// server revoke sooner, and RFC 8881 Section 10.4.5 recommends the lease period.
        /// Default value: null. Minimum value: greater than zero. Maximum value: 1 day.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan? RecallTimeout
        {
            get => _RecallTimeout;
            init
            {
                if (value.HasValue && (value.Value <= TimeSpan.Zero || value.Value > MaximumRecallTimeout))
                {
                    throw new ArgumentOutOfRangeException(nameof(RecallTimeout), value, "The recall timeout must be greater than zero and at most one day.");
                }

                _RecallTimeout = value;
            }
        }

        /// <summary>
        /// Gets how often an instance that holds delegations asks its <see cref="State.INfsStateStore"/> whether another
        /// instance wants one of them recalled (<see cref="State.INfsStateStore.GetRecallRequestsAsync"/>), in addition to
        /// asking before and after every request it handles. A host whose store can push notifications calls
        /// <see cref="OpenNfsServer.ProcessDelegationRecallRequestsAsync"/> instead of waiting.
        /// Default value: 1 second. Minimum value: 50 milliseconds. Maximum value: 5 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan RemoteRecallPollInterval
        {
            get => _RemoteRecallPollInterval;
            init
            {
                if (value < MinimumRemoteRecallPollInterval || value > MaximumRemoteRecallPollInterval)
                {
                    throw new ArgumentOutOfRangeException(nameof(RemoteRecallPollInterval), value, "The remote recall poll interval must be between 50 milliseconds and 5 minutes.");
                }

                _RemoteRecallPollInterval = value;
            }
        }

        /// <summary>
        /// Gets the largest number of delegations one listener holds at once. An OPEN beyond it gets no delegation
        /// (OPEN_DELEGATE_NONE, or WND4_RESOURCE on NFSv4.1 when the client asked for one).
        /// Default value: 10,000. Minimum value: 1. Maximum value: 10,000,000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumDelegations
        {
            get => _MaximumDelegations;
            init
            {
                if (value < 1 || value > MaximumDelegationLimit)
                {
                    throw new ArgumentOutOfRangeException(nameof(MaximumDelegations), value, "The delegation limit must be between 1 and " + MaximumDelegationLimit + ".");
                }

                _MaximumDelegations = value;
            }
        }

        /// <summary>
        /// Gets the largest number of delegations one client holds at once. Default value: 1,000. Minimum value: 1.
        /// Maximum value: 10,000,000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumDelegationsPerClient
        {
            get => _MaximumDelegationsPerClient;
            init
            {
                if (value < 1 || value > MaximumDelegationLimit)
                {
                    throw new ArgumentOutOfRangeException(nameof(MaximumDelegationsPerClient), value, "The per-client delegation limit must be between 1 and " + MaximumDelegationLimit + ".");
                }

                _MaximumDelegationsPerClient = value;
            }
        }

        /// <summary>
        /// Returns the recall timeout that applies with the given lease time: <see cref="RecallTimeout"/> or the lease
        /// time, whichever is longer.
        /// </summary>
        /// <param name="leaseTime">The lease time of the listener.</param>
        /// <returns>The effective recall timeout.</returns>
        public TimeSpan GetEffectiveRecallTimeout(TimeSpan leaseTime)
        {
            TimeSpan configured = _RecallTimeout ?? leaseTime;
            return configured < leaseTime ? leaseTime : configured;
        }
    }
}
