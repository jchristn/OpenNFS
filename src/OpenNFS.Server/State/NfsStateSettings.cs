namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// Settings that tie one server instance to an <see cref="INfsStateStore"/> and control its grace period.
    /// </summary>
    /// <remarks>
    /// Use one <see cref="NfsStateSettings"/> object per server instance: the default store and the default
    /// instance id belong to the settings object, so two servers built from the same object behave as one instance.
    /// Values are set with object initializers and validated when set. Reading is thread safe.
    /// </remarks>
    public sealed class NfsStateSettings
    {
        /// <summary>
        /// Default grace period duration: 5 minutes, the NFSv4.0 default lease period.
        /// </summary>
        public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromMinutes(5);

        /// <summary>
        /// Largest accepted grace period duration: 1 day.
        /// </summary>
        public static readonly TimeSpan MaximumGracePeriod = TimeSpan.FromDays(1);

        /// <summary>
        /// Largest accepted instance id length, in characters: 256.
        /// </summary>
        public const int MaximumInstanceIdLength = 256;

        private readonly object _SyncRoot = new object();
        private INfsStateStore? _Store;
        private INfsStateStore? _DefaultStore;
        private string _InstanceId = Guid.NewGuid().ToString("N");
        private TimeSpan _GracePeriod = DefaultGracePeriod;
        private NfsStateConflictScope _LockConflictScope = NfsStateConflictScope.OtherInstances;
        private NfsNlmReclaimPolicy _NlmReclaimPolicy = NfsNlmReclaimPolicy.Accept;
        private NfsStateLimits _Limits = new NfsStateLimits();

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateSettings"/> class with the defaults: a private
        /// <see cref="InMemoryNfsStateStore"/>, a random instance id, a 5 minute grace period, and
        /// <see cref="NfsStateConflictScope.OtherInstances"/> lock arbitration.
        /// </summary>
        public NfsStateSettings()
        {
        }

        /// <summary>
        /// Gets the store this instance shares with the rest of its cluster.
        /// Default value: null, which means a private <see cref="InMemoryNfsStateStore"/> created on first use.
        /// </summary>
        public INfsStateStore? Store
        {
            get => _Store;
            init => _Store = value;
        }

        /// <summary>
        /// Gets the identifier of this server instance. Every instance sharing a store needs a distinct id; an instance
        /// that restarts may reuse its id (the host then reports the restart to <see cref="NfsClusterGraceCoordinator"/>).
        /// Default value: a random 32-character hexadecimal string. Maximum length: <see cref="MaximumInstanceIdLength"/>.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when set to an empty or whitespace value.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a value longer than <see cref="MaximumInstanceIdLength"/>.</exception>
        public string InstanceId
        {
            get => _InstanceId;
            init
            {
                NfsStateGuard.RequireText(value, nameof(InstanceId));
                if (value.Length > MaximumInstanceIdLength)
                {
                    throw new ArgumentOutOfRangeException(nameof(InstanceId), value.Length, "The instance id must not be longer than " + MaximumInstanceIdLength + " characters.");
                }

                _InstanceId = value;
            }
        }

        /// <summary>
        /// Gets how long a grace period started by this instance lasts (RFC 7530 section 9.6.2: at least the lease
        /// period). Applies to NFSv4.0 server restarts and is the default for <see cref="NfsClusterGraceCoordinator"/>.
        /// Default value: 5 minutes. Minimum value: greater than zero. Maximum value: <see cref="MaximumGracePeriod"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan GracePeriod
        {
            get => _GracePeriod;
            init
            {
                if (value <= TimeSpan.Zero || value > MaximumGracePeriod)
                {
                    throw new ArgumentOutOfRangeException(nameof(GracePeriod), value, "The grace period must be greater than zero and at most one day.");
                }

                _GracePeriod = value;
            }
        }

        /// <summary>
        /// Gets which instances' byte-range locks the store considers when a lock is requested through this instance.
        /// Default value: <see cref="NfsStateConflictScope.OtherInstances"/>, where the host
        /// <see cref="Abstractions.Capabilities.INfsLocking"/> decides local conflicts and the store arbitrates between
        /// instances. Use <see cref="NfsStateConflictScope.AllInstances"/> when the host lock manager grants everything.
        /// </summary>
        public NfsStateConflictScope LockConflictScope
        {
            get => _LockConflictScope;
            init
            {
                if (value != NfsStateConflictScope.OtherInstances && value != NfsStateConflictScope.AllInstances)
                {
                    throw new ArgumentOutOfRangeException(nameof(LockConflictScope), value, "Unknown conflict scope.");
                }

                _LockConflictScope = value;
            }
        }

        /// <summary>
        /// Gets which lock reclaims of NFSv3 clients are granted.
        /// Default value: <see cref="NfsNlmReclaimPolicy.Accept"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not a defined policy.</exception>
        public NfsNlmReclaimPolicy NlmReclaimPolicy
        {
            get => _NlmReclaimPolicy;
            init
            {
                if (!Enum.IsDefined(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(NlmReclaimPolicy), value, "Unknown reclaim policy.");
                }

                _NlmReclaimPolicy = value;
            }
        }

        /// <summary>
        /// Gets a value indicating whether NFSv4.1 and 4.2 <c>SEQUENCE</c> replies carry <c>SEQ4_STATUS_ADMIN_STATE_REVOKED</c>
        /// while a client has not freed all state revoked with <see cref="OpenNfsServer.RevokeOpenAsync"/>,
        /// <see cref="OpenNfsServer.RevokeLocksAsync"/> or <see cref="OpenNfsServer.RevokeClientAsync"/> (RFC 8881 Section 18.46.3).
        /// Default value: true, as the specification has it.
        /// </summary>
        /// <remarks>
        /// Set it to false for Linux clients. A Linux client (seen with 7.0) that gets the flag gives up every lock it holds on the
        /// server, not only the revoked one, and never frees the revoked lock, so the flag stays and it loses the locks it takes
        /// later as well. Without the flag it learns of the revocation from <c>NFS4ERR_ADMIN_REVOKED</c> when it uses the state,
        /// frees the stateid, and keeps everything else.
        /// </remarks>
        public bool ReportRevokedState { get; init; } = true;

        /// <summary>
        /// Gets the bounds on the client, open, lock, session, and duplicate-request-cache state this instance keeps in
        /// memory (see <see cref="NfsStateLimits"/> and <c>docs/hardening-limits.md</c>).
        /// Default value: a new <see cref="NfsStateLimits"/> with the documented defaults.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public NfsStateLimits Limits
        {
            get => _Limits;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _Limits = value;
            }
        }

        /// <summary>
        /// Gets the store in use: <see cref="Store"/> when set, otherwise this settings object's private in-memory store.
        /// </summary>
        public INfsStateStore ResolvedStore
        {
            get
            {
                if (_Store is not null)
                {
                    return _Store;
                }

                lock (_SyncRoot)
                {
                    return _DefaultStore ??= new InMemoryNfsStateStore(_Limits.MaximumLockRangesPerOwner);
                }
            }
        }
    }
}
