namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Configures <see cref="OpenNfsManagedKerberosMechanism"/>.
    /// </summary>
    /// <remarks>
    /// Read once by the mechanism's constructor; later changes have no effect on a mechanism already built. Not thread
    /// safe while being changed.
    /// </remarks>
    public sealed class OpenNfsManagedKerberosMechanismOptions
    {
        /// <summary>
        /// The default <see cref="MaximumClockSkew"/>: five minutes (RFC 4120 Section 1.6 suggests five minutes as a
        /// typical value).
        /// </summary>
        public static readonly TimeSpan DefaultMaximumClockSkew = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The default <see cref="IdleContextLifetime"/>: one hour.
        /// </summary>
        public static readonly TimeSpan DefaultIdleContextLifetime = TimeSpan.FromHours(1);

        /// <summary>
        /// The default <see cref="MaximumContexts"/>: 16384.
        /// </summary>
        public const int DefaultMaximumContexts = 16384;

        private IOpenNfsKerberosAcceptor _Acceptor;
        private IOpenNfsKerberosReplayCache _ReplayCache = new OpenNfsKerberosInMemoryReplayCache();
        private TimeSpan _MaximumClockSkew = DefaultMaximumClockSkew;
        private TimeSpan _IdleContextLifetime = DefaultIdleContextLifetime;
        private int _MaximumContexts = DefaultMaximumContexts;
        private IReadOnlyList<KerberosEncryptionType> _EncryptionTypes = new KerberosEncryptionType[]
        {
            KerberosEncryptionType.Aes256CtsHmacSha384192,
            KerberosEncryptionType.Aes128CtsHmacSha256128,
            KerberosEncryptionType.Aes256CtsHmacSha196,
            KerberosEncryptionType.Aes128CtsHmacSha196,
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsManagedKerberosMechanismOptions"/> class.
        /// </summary>
        /// <param name="acceptor">The source of service keys and principal authorization.</param>
        /// <exception cref="ArgumentNullException"><paramref name="acceptor"/> is null.</exception>
        public OpenNfsManagedKerberosMechanismOptions(IOpenNfsKerberosAcceptor acceptor)
        {
            ArgumentNullException.ThrowIfNull(acceptor);
            _Acceptor = acceptor;
        }

        /// <summary>
        /// Gets or sets the source of service keys and principal authorization. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        public IOpenNfsKerberosAcceptor Acceptor
        {
            get => _Acceptor;
            set => _Acceptor = value ?? throw new ArgumentNullException(nameof(value), "The Kerberos acceptor cannot be null.");
        }

        /// <summary>
        /// Gets or sets the cache of accepted authenticators (RFC 4120 Section 3.2.3). Default: a new
        /// <see cref="OpenNfsKerberosInMemoryReplayCache"/>. Servers that share service keys should share one cache.
        /// Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        public IOpenNfsKerberosReplayCache ReplayCache
        {
            get => _ReplayCache;
            set => _ReplayCache = value ?? throw new ArgumentNullException(nameof(value), "The Kerberos replay cache cannot be null.");
        }

        /// <summary>
        /// Gets or sets the largest difference allowed between the authenticator's time and the server's clock, and the
        /// grace applied to ticket start and end times (RFC 4120 Section 3.2.3, KRB_AP_ERR_SKEW). Default: five minutes.
        /// Minimum: zero. Maximum: one hour.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or above one hour.</exception>
        public TimeSpan MaximumClockSkew
        {
            get => _MaximumClockSkew;
            set
            {
                if (value < TimeSpan.Zero || value > TimeSpan.FromHours(1))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum clock skew must be between zero and one hour.");
                }

                _MaximumClockSkew = value;
            }
        }

        /// <summary>
        /// Gets or sets how long an established context may go unused before the mechanism forgets it; the client then
        /// gets <c>RPCSEC_GSS_CREDPROBLEM</c> and creates a new one. A context is also forgotten when its ticket expires.
        /// Default: one hour. Minimum: one second. Maximum: seven days.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is outside the range.</exception>
        public TimeSpan IdleContextLifetime
        {
            get => _IdleContextLifetime;
            set
            {
                if (value < TimeSpan.FromSeconds(1) || value > TimeSpan.FromDays(7))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The idle context lifetime must be between one second and seven days.");
                }

                _IdleContextLifetime = value;
            }
        }

        /// <summary>
        /// Gets or sets the largest number of established contexts the mechanism keeps; past it the least recently used
        /// is forgotten. Default: 16384. Minimum: 1. Maximum: 1048576.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is outside the range.</exception>
        public int MaximumContexts
        {
            get => _MaximumContexts;
            set
            {
                if (value < 1 || value > 1048576)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum context count must be between 1 and 1048576.");
                }

                _MaximumContexts = value;
            }
        }

        /// <summary>
        /// Gets or sets the encryption types the mechanism accepts for tickets, session keys and subkeys. Default: the four
        /// AES types of RFC 3962 and RFC 8009. Types OpenNFS does not implement (DES, triple DES, RC4) are never accepted.
        /// Never null or empty; the list is copied.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        /// <exception cref="ArgumentException">The value is empty or names no implemented type.</exception>
        public IReadOnlyList<KerberosEncryptionType> EncryptionTypes
        {
            get => _EncryptionTypes;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                List<KerberosEncryptionType> copy = new List<KerberosEncryptionType>(value);
                if (!copy.Exists(KerberosCryptography.IsSupported))
                {
                    throw new ArgumentException("At least one implemented encryption type (aes128-cts-hmac-sha1-96, aes256-cts-hmac-sha1-96, aes128-cts-hmac-sha256-128, aes256-cts-hmac-sha384-192) must be enabled.", nameof(value));
                }

                _EncryptionTypes = copy.ToArray();
            }
        }

        /// <summary>
        /// Gets or sets an optional sink for one line per refused context creation, naming the reason (for example a
        /// clock skew or a missing key). Default: null. Called from many connections at once; must be thread safe.
        /// </summary>
        public Action<string>? DiagnosticLogger { get; set; }
    }
}
