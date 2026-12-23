namespace OpenNFS.Rpc.Replay
{
    using System;

    /// <summary>
    /// One entry of an <see cref="RpcReplayCache{TKey, TValue}"/>.
    /// </summary>
    /// <typeparam name="TKey">The correlation-key type.</typeparam>
    /// <typeparam name="TValue">The cached reply value type.</typeparam>
    internal sealed class RpcReplayCacheEntry<TKey, TValue>
        where TKey : notnull
    {
        internal RpcReplayCacheEntry(TKey key, TValue value, DateTimeOffset expiresAt, long size)
        {
            Key = key;
            Value = value;
            ExpiresAt = expiresAt;
            Size = size;
        }

        internal TKey Key { get; }

        internal TValue Value { get; }

        internal DateTimeOffset ExpiresAt { get; }

        internal long Size { get; }
    }
}
