namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A process-local <see cref="IOpenNfsKerberosReplayCache"/>. Expired entries are swept at most every 30 seconds.
    /// </summary>
    /// <remarks>Thread safe. Use a shared implementation when several servers accept the same service keys.</remarks>
    public sealed class OpenNfsKerberosInMemoryReplayCache : IOpenNfsKerberosReplayCache
    {
        private static readonly TimeSpan _SweepInterval = TimeSpan.FromSeconds(30);

        private readonly object _Lock = new object();
        private readonly Dictionary<string, DateTimeOffset> _Entries = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        private DateTimeOffset _NextSweep = DateTimeOffset.MinValue;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsKerberosInMemoryReplayCache"/> class.
        /// </summary>
        public OpenNfsKerberosInMemoryReplayCache()
        {
        }

        /// <summary>
        /// Gets the number of entries held, including expired ones not yet swept.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_Lock)
                {
                    return _Entries.Count;
                }
            }
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        public ValueTask<bool> TryAddAsync(string key, DateTimeOffset expiresAt, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(key);
            cancellationToken.ThrowIfCancellationRequested();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            lock (_Lock)
            {
                if (now >= _NextSweep)
                {
                    List<string> expired = new List<string>();
                    foreach (KeyValuePair<string, DateTimeOffset> entry in _Entries)
                    {
                        if (entry.Value < now)
                        {
                            expired.Add(entry.Key);
                        }
                    }

                    foreach (string expiredKey in expired)
                    {
                        _Entries.Remove(expiredKey);
                    }

                    _NextSweep = now + _SweepInterval;
                }

                if (_Entries.TryGetValue(key, out DateTimeOffset existing) && existing >= now)
                {
                    return new ValueTask<bool>(false);
                }

                _Entries[key] = expiresAt;
                return new ValueTask<bool>(true);
            }
        }
    }
}
