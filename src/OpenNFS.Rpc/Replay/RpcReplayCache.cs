namespace OpenNFS.Rpc.Replay
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Provides an in-memory replay cache with explicit timestamp-based expiry and bounds on its entry count and size.
    /// </summary>
    /// <remarks>
    /// An expired entry is dropped when it is looked up or when <see cref="PurgeExpired"/> runs; when a bound is reached,
    /// entries are evicted oldest first, so the cache never holds more than <see cref="MaximumEntries"/> entries or
    /// <see cref="MaximumBytes"/> bytes whether or not anyone purges it. All members are thread safe.
    /// </remarks>
    /// <typeparam name="TKey">The correlation-key type.</typeparam>
    /// <typeparam name="TValue">The cached reply value type.</typeparam>
    public sealed class RpcReplayCache<TKey, TValue>
        where TKey : notnull
    {
        /// <summary>
        /// Default for <see cref="MaximumEntries"/>: 4096.
        /// </summary>
        public const int DefaultMaximumEntries = 4096;

        /// <summary>
        /// Largest accepted <see cref="MaximumEntries"/>: 1048576.
        /// </summary>
        public const int MaximumEntriesLimit = 1024 * 1024;

        private readonly object gate;
        private readonly Dictionary<TKey, LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>> entries;
        private readonly LinkedList<RpcReplayCacheEntry<TKey, TValue>> order;
        private readonly Func<TValue, long>? measure;
        private long totalBytes;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcReplayCache{TKey, TValue}"/> class that holds at most
        /// <see cref="DefaultMaximumEntries"/> entries and does not bound their size.
        /// </summary>
        /// <param name="entryLifetime">The lifetime assigned to each cached entry. Must be greater than zero.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="entryLifetime"/> is not positive.</exception>
        public RpcReplayCache(TimeSpan entryLifetime)
            : this(entryLifetime, DefaultMaximumEntries, long.MaxValue, null)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcReplayCache{TKey, TValue}"/> class.
        /// </summary>
        /// <param name="entryLifetime">The lifetime assigned to each cached entry. Must be greater than zero.</param>
        /// <param name="maximumEntries">The largest number of entries kept. Minimum 1, maximum <see cref="MaximumEntriesLimit"/>.</param>
        /// <param name="maximumBytes">
        /// The largest total size of the entries kept, as reported by <paramref name="measure"/>. Must be greater than zero.
        /// Ignored when <paramref name="measure"/> is null.
        /// </param>
        /// <param name="measure">Returns the size in bytes of a value, or null to bound the entry count only.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when an argument is outside its range.</exception>
        public RpcReplayCache(TimeSpan entryLifetime, int maximumEntries, long maximumBytes, Func<TValue, long>? measure)
        {
            if (entryLifetime <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(entryLifetime), entryLifetime, "The replay-cache entry lifetime must be greater than zero.");
            }

            if (maximumEntries < 1 || maximumEntries > MaximumEntriesLimit)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumEntries), maximumEntries, "The replay-cache entry bound must be between 1 and " + MaximumEntriesLimit + ".");
            }

            if (maximumBytes <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumBytes), maximumBytes, "The replay-cache size bound must be greater than zero.");
            }

            gate = new object();
            entries = new Dictionary<TKey, LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>>();
            order = new LinkedList<RpcReplayCacheEntry<TKey, TValue>>();
            this.measure = measure;
            EntryLifetime = entryLifetime;
            MaximumEntries = maximumEntries;
            MaximumBytes = measure is null ? long.MaxValue : maximumBytes;
        }

        /// <summary>
        /// Gets the configured replay-cache entry lifetime.
        /// </summary>
        public TimeSpan EntryLifetime { get; }

        /// <summary>
        /// Gets the largest number of entries kept; storing past it evicts the oldest entry.
        /// </summary>
        public int MaximumEntries { get; }

        /// <summary>
        /// Gets the largest total size of the entries kept, in bytes; <see cref="long.MaxValue"/> when sizes are not measured.
        /// </summary>
        public long MaximumBytes { get; }

        /// <summary>
        /// Gets the current number of cached entries.
        /// </summary>
        public int Count
        {
            get
            {
                lock (gate)
                {
                    return entries.Count;
                }
            }
        }

        /// <summary>
        /// Gets the current total size of the cached entries in bytes; zero when sizes are not measured.
        /// </summary>
        public long TotalBytes
        {
            get
            {
                lock (gate)
                {
                    return totalBytes;
                }
            }
        }

        /// <summary>
        /// Purges all expired entries at or before the supplied timestamp.
        /// </summary>
        /// <param name="now">The timestamp used for expiry evaluation.</param>
        /// <returns>The number of entries removed.</returns>
        public int PurgeExpired(DateTimeOffset now)
        {
            lock (gate)
            {
                int removed = 0;
                LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>? node = order.First;
                while (node is not null)
                {
                    LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>? next = node.Next;
                    if (node.Value.ExpiresAt <= now)
                    {
                        RemoveUnlocked(node);
                        removed++;
                    }

                    node = next;
                }

                return removed;
            }
        }

        /// <summary>
        /// Stores or replaces a cached value. The entry is not stored when its size alone exceeds <see cref="MaximumBytes"/>.
        /// </summary>
        /// <param name="key">The correlation key.</param>
        /// <param name="value">The cached value.</param>
        /// <param name="storedAt">The timestamp at which the value was stored.</param>
        public void Store(TKey key, TValue value, DateTimeOffset storedAt)
        {
            long size = measure is null ? 0L : Math.Max(0L, measure(value));
            lock (gate)
            {
                if (entries.TryGetValue(key, out LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>? existing))
                {
                    RemoveUnlocked(existing);
                }

                if (size > MaximumBytes)
                {
                    return;
                }

                while (order.First is not null && (entries.Count >= MaximumEntries || totalBytes + size > MaximumBytes))
                {
                    RemoveUnlocked(order.First);
                }

                LinkedListNode<RpcReplayCacheEntry<TKey, TValue>> node =
                    order.AddLast(new RpcReplayCacheEntry<TKey, TValue>(key, value, storedAt + EntryLifetime, size));
                entries[key] = node;
                totalBytes += size;
            }
        }

        /// <summary>
        /// Attempts to retrieve a non-expired cached value.
        /// </summary>
        /// <param name="key">The correlation key.</param>
        /// <param name="now">The timestamp used for expiry evaluation.</param>
        /// <param name="value">The cached value when found.</param>
        /// <returns><see langword="true"/> when a non-expired value exists; otherwise <see langword="false"/>.</returns>
        public bool TryGet(TKey key, DateTimeOffset now, out TValue? value)
        {
            lock (gate)
            {
                if (!entries.TryGetValue(key, out LinkedListNode<RpcReplayCacheEntry<TKey, TValue>>? node))
                {
                    value = default;
                    return false;
                }

                if (node.Value.ExpiresAt <= now)
                {
                    RemoveUnlocked(node);
                    value = default;
                    return false;
                }

                value = node.Value.Value;
                return true;
            }
        }

        private void RemoveUnlocked(LinkedListNode<RpcReplayCacheEntry<TKey, TValue>> node)
        {
            entries.Remove(node.Value.Key);
            order.Remove(node);
            totalBytes -= node.Value.Size;
        }
    }
}
