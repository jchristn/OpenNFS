namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// Upper bounds on the protocol state one server instance keeps in memory for its NFSv4 clients and its duplicate
    /// request caches, so that no client, and no number of clients, can exhaust the host's memory.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every bound is checked before the state it guards is allocated. A request that would pass a bound is refused with
    /// the error its protocol defines for the operation (see <c>docs/hardening-limits.md</c>), and the server keeps
    /// serving every other client. NFSv4.0 and NFSv4.1/4.2 keep separate client tables, and each table is bounded on its
    /// own by <see cref="MaximumClients"/>.
    /// </para>
    /// <para>
    /// Values are set with object initializers and validated when set; reading is thread safe. Assign an instance to
    /// <see cref="NfsStateSettings.Limits"/>.
    /// </para>
    /// </remarks>
    public sealed class NfsStateLimits
    {
        /// <summary>
        /// Default for <see cref="MaximumClients"/>: 4096.
        /// </summary>
        public const int DefaultMaximumClients = 4096;

        /// <summary>
        /// Default for <see cref="MaximumOpenOwnersPerClient"/>: 4096.
        /// </summary>
        public const int DefaultMaximumOpenOwnersPerClient = 4096;

        /// <summary>
        /// Default for <see cref="MaximumOpensPerClient"/>: 16384.
        /// </summary>
        public const int DefaultMaximumOpensPerClient = 16384;

        /// <summary>
        /// Default for <see cref="MaximumLockOwnersPerClient"/>: 4096.
        /// </summary>
        public const int DefaultMaximumLockOwnersPerClient = 4096;

        /// <summary>
        /// Default for <see cref="MaximumLockRangesPerOwner"/>: 4096.
        /// </summary>
        public const int DefaultMaximumLockRangesPerOwner = 4096;

        /// <summary>
        /// Default for <see cref="MaximumSessionsPerClient"/>: 16.
        /// </summary>
        public const int DefaultMaximumSessionsPerClient = 16;

        /// <summary>
        /// Default for <see cref="MaximumSlotsPerSession"/>: 64.
        /// </summary>
        public const int DefaultMaximumSlotsPerSession = 64;

        /// <summary>
        /// Default for <see cref="MaximumConnectionsPerSession"/>: 64.
        /// </summary>
        public const int DefaultMaximumConnectionsPerSession = 64;

        /// <summary>
        /// Default for <see cref="MaximumSessionReplyCacheBytes"/>: 256 MiB.
        /// </summary>
        public const long DefaultMaximumSessionReplyCacheBytes = 256L * 1024L * 1024L;

        /// <summary>
        /// Default for <see cref="MaximumDuplicateRequestEntries"/>: 4096.
        /// </summary>
        public const int DefaultMaximumDuplicateRequestEntries = 4096;

        /// <summary>
        /// Default for <see cref="MaximumDuplicateRequestBytes"/>: 32 MiB.
        /// </summary>
        public const long DefaultMaximumDuplicateRequestBytes = 32L * 1024L * 1024L;

        /// <summary>
        /// Largest value accepted by the per-client and per-owner count limits: 1048576.
        /// </summary>
        public const int MaximumCountLimit = 1024 * 1024;

        /// <summary>
        /// Smallest value accepted by <see cref="MaximumSessionReplyCacheBytes"/>: 64 KiB.
        /// </summary>
        public const long MinimumSessionReplyCacheBytes = 64L * 1024L;

        /// <summary>
        /// Largest value accepted by <see cref="MaximumSessionReplyCacheBytes"/> and <see cref="MaximumDuplicateRequestBytes"/>: 64 GiB.
        /// </summary>
        public const long MaximumByteLimit = 64L * 1024L * 1024L * 1024L;

        /// <summary>
        /// Smallest value accepted by <see cref="MaximumDuplicateRequestBytes"/>: 64 KiB.
        /// </summary>
        public const long MinimumDuplicateRequestBytes = 64L * 1024L;

        private int _MaximumClients = DefaultMaximumClients;
        private int _MaximumOpenOwnersPerClient = DefaultMaximumOpenOwnersPerClient;
        private int _MaximumOpensPerClient = DefaultMaximumOpensPerClient;
        private int _MaximumLockOwnersPerClient = DefaultMaximumLockOwnersPerClient;
        private int _MaximumLockRangesPerOwner = DefaultMaximumLockRangesPerOwner;
        private int _MaximumSessionsPerClient = DefaultMaximumSessionsPerClient;
        private int _MaximumSlotsPerSession = DefaultMaximumSlotsPerSession;
        private int _MaximumConnectionsPerSession = DefaultMaximumConnectionsPerSession;
        private long _MaximumSessionReplyCacheBytes = DefaultMaximumSessionReplyCacheBytes;
        private int _MaximumDuplicateRequestEntries = DefaultMaximumDuplicateRequestEntries;
        private long _MaximumDuplicateRequestBytes = DefaultMaximumDuplicateRequestBytes;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateLimits"/> class with the documented defaults.
        /// </summary>
        public NfsStateLimits()
        {
        }

        /// <summary>
        /// Gets the largest number of client records, confirmed and unconfirmed, one NFSv4 minor-version table holds
        /// (NFSv4.0 SETCLIENTID, RFC 7530 Section 16.33; NFSv4.1 EXCHANGE_ID, RFC 8881 Section 18.35).
        /// At the bound, a new client first takes the place of the oldest unconfirmed record (an unconfirmed record
        /// holds no state); when every record is confirmed, NFSv4.0 SETCLIENTID gets <c>NFS4ERR_RESOURCE</c> and NFSv4.1
        /// EXCHANGE_ID gets <c>NFS4ERR_DELAY</c>. Expired clients are reaped before the bound is checked.
        /// Default value: <see cref="DefaultMaximumClients"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumClients
        {
            get => _MaximumClients;
            init => _MaximumClients = RequireCount(value, nameof(MaximumClients));
        }

        /// <summary>
        /// Gets the largest number of open-owners one client may hold (RFC 7530 Section 9.1.5, RFC 8881 Section 8.2).
        /// An NFSv4.0 open-owner with no open state is released to make room once its last use is a lease period old
        /// (RFC 7530 Section 9.1.10); otherwise an OPEN naming a new open-owner gets <c>NFS4ERR_RESOURCE</c> (NFSv4.0)
        /// or <c>NFS4ERR_NOSPC</c> (NFSv4.1).
        /// Default value: <see cref="DefaultMaximumOpenOwnersPerClient"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumOpenOwnersPerClient
        {
            get => _MaximumOpenOwnersPerClient;
            init => _MaximumOpenOwnersPerClient = RequireCount(value, nameof(MaximumOpenOwnersPerClient));
        }

        /// <summary>
        /// Gets the largest number of open stateids (one per open-owner and file) one client may hold. An OPEN that
        /// needs a new open stateid past the bound gets <c>NFS4ERR_RESOURCE</c> (NFSv4.0, RFC 7530 Section 16.16) or
        /// <c>NFS4ERR_NOSPC</c> (NFSv4.1, RFC 8881 Section 18.16); an OPEN that upgrades an existing open stateid is not
        /// affected.
        /// Default value: <see cref="DefaultMaximumOpensPerClient"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumOpensPerClient
        {
            get => _MaximumOpensPerClient;
            init => _MaximumOpensPerClient = RequireCount(value, nameof(MaximumOpensPerClient));
        }

        /// <summary>
        /// Gets the largest number of lock-owners one client may hold. A LOCK naming a new lock-owner past the bound gets
        /// <c>NFS4ERR_RESOURCE</c> (NFSv4.0, RFC 7530 Section 16.10) or <c>NFS4ERR_DELAY</c> (NFSv4.1, RFC 8881
        /// Section 18.10, which lists neither NFS4ERR_RESOURCE nor NFS4ERR_NOSPC for LOCK). In NFSv4.1 it also bounds the
        /// client's lock stateids (one per lock-owner and file), and lock-owners with no lock stateid left are released
        /// to make room.
        /// Default value: <see cref="DefaultMaximumLockOwnersPerClient"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumLockOwnersPerClient
        {
            get => _MaximumLockOwnersPerClient;
            init => _MaximumLockOwnersPerClient = RequireCount(value, nameof(MaximumLockOwnersPerClient));
        }

        /// <summary>
        /// Gets the largest number of distinct byte ranges one lock-owner may hold on one file, counted after adjacent and
        /// overlapping ranges of the same type are merged. A LOCK that would leave the owner with more ranges gets
        /// <c>NFS4ERR_RESOURCE</c> (NFSv4.0), <c>NFS4ERR_DELAY</c> (NFSv4.1), or <c>NLM4_DENIED_NOLOCKS</c> (NLM). The
        /// bound applies to the shared state store's lock table and to the NFSv4.1 lock stateid.
        /// Default value: <see cref="DefaultMaximumLockRangesPerOwner"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumLockRangesPerOwner
        {
            get => _MaximumLockRangesPerOwner;
            init => _MaximumLockRangesPerOwner = RequireCount(value, nameof(MaximumLockRangesPerOwner));
        }

        /// <summary>
        /// Gets the largest number of NFSv4.1 sessions one client ID may hold. CREATE_SESSION past the bound gets
        /// <c>NFS4ERR_NOSPC</c> (RFC 8881 Section 18.36.4, phase 4).
        /// Default value: <see cref="DefaultMaximumSessionsPerClient"/>. Minimum value: 1. Maximum value: 1024.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumSessionsPerClient
        {
            get => _MaximumSessionsPerClient;
            init => _MaximumSessionsPerClient = RequireRange(value, 1, 1024, nameof(MaximumSessionsPerClient));
        }

        /// <summary>
        /// Gets the largest number of fore-channel slots one NFSv4.1 session gets: CREATE_SESSION negotiates the client's
        /// <c>ca_maxrequests</c> down to this value (RFC 8881 Section 18.36.3), and SEQUENCE on a higher slot gets
        /// <c>NFS4ERR_BADSLOT</c>.
        /// Default value: <see cref="DefaultMaximumSlotsPerSession"/>. Minimum value: 1. Maximum value: 1024.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumSlotsPerSession
        {
            get => _MaximumSlotsPerSession;
            init => _MaximumSlotsPerSession = RequireRange(value, 1, 1024, nameof(MaximumSlotsPerSession));
        }

        /// <summary>
        /// Gets the largest number of connections bound to one NFSv4.1 session. BIND_CONN_TO_SESSION past the bound gets
        /// <c>NFS4ERR_DELAY</c> (RFC 8881 Section 18.34, whose error list has no NFS4ERR_NOSPC); a connection a SEQUENCE
        /// would bind implicitly past the bound is served without being bound. Closed connections are unbound.
        /// Default value: <see cref="DefaultMaximumConnectionsPerSession"/>. Minimum value: 1. Maximum value: 4096.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumConnectionsPerSession
        {
            get => _MaximumConnectionsPerSession;
            init => _MaximumConnectionsPerSession = RequireRange(value, 1, 4096, nameof(MaximumConnectionsPerSession));
        }

        /// <summary>
        /// Gets the total number of bytes the NFSv4.1 session reply caches of one server instance may reserve. Each session
        /// reserves its slot count times its negotiated <c>ca_maxresponsesize_cached</c> when it is created
        /// (RFC 8881 Section 2.10.6.1) and returns the reservation when it is destroyed or its client is reaped. When the
        /// budget left cannot hold every requested slot, CREATE_SESSION grants fewer slots; when it cannot hold one slot,
        /// CREATE_SESSION gets <c>NFS4ERR_NOSPC</c> (RFC 8881 Section 18.36.4, phase 4).
        /// Default value: <see cref="DefaultMaximumSessionReplyCacheBytes"/>. Minimum value: <see cref="MinimumSessionReplyCacheBytes"/>.
        /// Maximum value: <see cref="MaximumByteLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public long MaximumSessionReplyCacheBytes
        {
            get => _MaximumSessionReplyCacheBytes;
            init => _MaximumSessionReplyCacheBytes = RequireBytes(value, MinimumSessionReplyCacheBytes, nameof(MaximumSessionReplyCacheBytes));
        }

        /// <summary>
        /// Gets the largest number of replies the NFSv3 duplicate request cache keeps. Only non-idempotent procedures
        /// (SETATTR, WRITE, CREATE, MKDIR, SYMLINK, MKNOD, REMOVE, RMDIR, RENAME, LINK) are cached; at the bound
        /// the oldest entry is evicted.
        /// Default value: <see cref="DefaultMaximumDuplicateRequestEntries"/>. Minimum value: 1. Maximum value: <see cref="MaximumCountLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumDuplicateRequestEntries
        {
            get => _MaximumDuplicateRequestEntries;
            init => _MaximumDuplicateRequestEntries = RequireCount(value, nameof(MaximumDuplicateRequestEntries));
        }

        /// <summary>
        /// Gets the largest number of reply bytes the NFSv3 duplicate request cache keeps; at the bound the oldest entries
        /// are evicted, and a single reply larger than the bound is not cached.
        /// Default value: <see cref="DefaultMaximumDuplicateRequestBytes"/>. Minimum value: <see cref="MinimumDuplicateRequestBytes"/>.
        /// Maximum value: <see cref="MaximumByteLimit"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public long MaximumDuplicateRequestBytes
        {
            get => _MaximumDuplicateRequestBytes;
            init => _MaximumDuplicateRequestBytes = RequireBytes(value, MinimumDuplicateRequestBytes, nameof(MaximumDuplicateRequestBytes));
        }

        private static int RequireCount(int value, string name)
        {
            return RequireRange(value, 1, MaximumCountLimit, name);
        }

        private static int RequireRange(int value, int minimum, int maximum, string name)
        {
            if (value < minimum || value > maximum)
            {
                throw new ArgumentOutOfRangeException(name, value, name + " must be between " + minimum + " and " + maximum + ".");
            }

            return value;
        }

        private static long RequireBytes(long value, long minimum, string name)
        {
            if (value < minimum || value > MaximumByteLimit)
            {
                throw new ArgumentOutOfRangeException(name, value, name + " must be between " + minimum + " and " + MaximumByteLimit + " bytes.");
            }

            return value;
        }
    }
}
