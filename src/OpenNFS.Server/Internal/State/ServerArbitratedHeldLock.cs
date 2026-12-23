namespace OpenNFS.Server.Internal.State
{
    /// <summary>
    /// One byte-range lock held in <see cref="ServerArbitratedNfsLocking"/>: the owner, the range [Start, End) with
    /// <see cref="ulong.MaxValue"/> meaning end of file, and whether it is exclusive.
    /// </summary>
    internal sealed class ServerArbitratedHeldLock
    {
        internal ServerArbitratedHeldLock(string ownerKey, NfsLockOwner owner, ulong start, ulong end, bool exclusive)
        {
            OwnerKey = ownerKey;
            Owner = owner;
            Start = start;
            End = end;
            Exclusive = exclusive;
        }

        internal string OwnerKey { get; }

        internal NfsLockOwner Owner { get; }

        internal ulong Start { get; }

        internal ulong End { get; }

        internal bool Exclusive { get; }
    }
}
