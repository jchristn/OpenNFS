namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Provides an in-memory <see cref="IRpcSecGssContextStore"/> suitable for single-process servers and tests.
    /// </summary>
    /// <remarks>
    /// The store keeps at most <see cref="MaximumContexts"/> contexts. Registering one more evicts the least recently used
    /// context (RFC 2203 Section 5.4: "An LRU mechanism or an aging mechanism should be employed by the server"). Lookups
    /// count as use. All members are thread safe.
    /// </remarks>
    public sealed class RpcSecGssInMemoryContextStore : IRpcSecGssContextStore
    {
        private readonly object _Gate;
        private readonly Dictionary<string, LinkedListNode<RpcSecGssContext>> _Entries;
        private readonly LinkedList<RpcSecGssContext> _Recency;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssInMemoryContextStore"/> class that keeps at most
        /// <see cref="RpcSecGssServerOptions.DefaultMaximumContexts"/> contexts.
        /// </summary>
        public RpcSecGssInMemoryContextStore()
            : this(RpcSecGssServerOptions.DefaultMaximumContexts)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssInMemoryContextStore"/> class.
        /// </summary>
        /// <param name="maximumContexts">
        /// The number of contexts kept before the least recently used one is evicted. Minimum:
        /// <see cref="RpcSecGssServerOptions.MinimumMaximumContexts"/>. Maximum: <see cref="RpcSecGssServerOptions.MaximumMaximumContexts"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumContexts"/> is outside the documented range.</exception>
        public RpcSecGssInMemoryContextStore(int maximumContexts)
        {
            if (maximumContexts < RpcSecGssServerOptions.MinimumMaximumContexts || maximumContexts > RpcSecGssServerOptions.MaximumMaximumContexts)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumContexts),
                    maximumContexts,
                    "The RPCSEC_GSS context limit must be between " + RpcSecGssServerOptions.MinimumMaximumContexts
                    + " and " + RpcSecGssServerOptions.MaximumMaximumContexts + ".");
            }

            _Gate = new object();
            _Entries = new Dictionary<string, LinkedListNode<RpcSecGssContext>>(StringComparer.Ordinal);
            _Recency = new LinkedList<RpcSecGssContext>();
            MaximumContexts = maximumContexts;
        }

        /// <summary>
        /// Gets the number of contexts kept before the least recently used one is evicted.
        /// </summary>
        public int MaximumContexts { get; }

        /// <summary>
        /// Gets the number of contexts currently registered.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_Gate)
                {
                    return _Entries.Count;
                }
            }
        }

        /// <summary>
        /// Gets or sets the callback invoked, outside the store lock, with the handle of each context the store evicts to
        /// stay within <see cref="MaximumContexts"/>. The server uses it to release the mechanism's state for that context.
        /// Default: <c>null</c>.
        /// </summary>
        internal Action<byte[]>? EvictionCallback { get; set; }

        /// <inheritdoc />
        public void Register(RpcSecGssContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            string key = ToKey(context.ContextHandle);
            byte[]? evicted = null;
            lock (_Gate)
            {
                if (_Entries.TryGetValue(key, out LinkedListNode<RpcSecGssContext>? existing))
                {
                    _Recency.Remove(existing);
                    _Entries.Remove(key);
                }
                else if (_Entries.Count >= MaximumContexts && _Recency.Last is not null)
                {
                    LinkedListNode<RpcSecGssContext> oldest = _Recency.Last;
                    _Recency.RemoveLast();
                    _Entries.Remove(ToKey(oldest.Value.ContextHandle));
                    evicted = oldest.Value.ContextHandle.ToArray();
                }

                _Entries[key] = _Recency.AddFirst(context);
            }

            if (evicted is not null)
            {
                EvictionCallback?.Invoke(evicted);
            }
        }

        /// <inheritdoc />
        public bool TryGet(ReadOnlyMemory<byte> contextHandle, out RpcSecGssContext? context)
        {
            string key = ToKey(contextHandle);
            lock (_Gate)
            {
                if (_Entries.TryGetValue(key, out LinkedListNode<RpcSecGssContext>? node))
                {
                    _Recency.Remove(node);
                    _Recency.AddFirst(node);
                    context = node.Value;
                    return true;
                }
            }

            context = null;
            return false;
        }

        /// <inheritdoc />
        public bool Remove(ReadOnlyMemory<byte> contextHandle)
        {
            string key = ToKey(contextHandle);
            lock (_Gate)
            {
                if (!_Entries.TryGetValue(key, out LinkedListNode<RpcSecGssContext>? node))
                {
                    return false;
                }

                _Recency.Remove(node);
                return _Entries.Remove(key);
            }
        }

        private static string ToKey(ReadOnlyMemory<byte> contextHandle)
        {
            return Convert.ToHexString(contextHandle.Span);
        }
    }
}
