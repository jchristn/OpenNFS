namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A bounded least-recently-used cache in front of the durable filehandle index, so memory does not grow with the
    /// number of handles. Not thread safe; the store serializes access.
    /// </summary>
    /// <typeparam name="TValue">The cached value type.</typeparam>
    internal sealed class DurableHandleCache<TValue>
    {
        private readonly int _Capacity;
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, TValue>>> _Entries;
        private readonly LinkedList<KeyValuePair<string, TValue>> _Order = new LinkedList<KeyValuePair<string, TValue>>();

        internal DurableHandleCache(int capacity)
        {
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "The cache capacity must be at least 1.");
            }

            _Capacity = capacity;
            _Entries = new Dictionary<string, LinkedListNode<KeyValuePair<string, TValue>>>(StringComparer.Ordinal);
        }

        internal int Count => _Entries.Count;

        internal bool TryGet(string key, out TValue value)
        {
            if (_Entries.TryGetValue(key, out LinkedListNode<KeyValuePair<string, TValue>>? node))
            {
                _Order.Remove(node);
                _Order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }

            value = default!;
            return false;
        }

        internal void Set(string key, TValue value)
        {
            if (_Entries.TryGetValue(key, out LinkedListNode<KeyValuePair<string, TValue>>? existing))
            {
                _Order.Remove(existing);
                _Entries.Remove(key);
            }

            LinkedListNode<KeyValuePair<string, TValue>> node = _Order.AddFirst(new KeyValuePair<string, TValue>(key, value));
            _Entries[key] = node;
            while (_Entries.Count > _Capacity && _Order.Last is not null)
            {
                _Entries.Remove(_Order.Last.Value.Key);
                _Order.RemoveLast();
            }
        }

        internal void Remove(string key)
        {
            if (_Entries.TryGetValue(key, out LinkedListNode<KeyValuePair<string, TValue>>? node))
            {
                _Order.Remove(node);
                _Entries.Remove(key);
            }
        }

        internal void Clear()
        {
            _Entries.Clear();
            _Order.Clear();
        }
    }
}
