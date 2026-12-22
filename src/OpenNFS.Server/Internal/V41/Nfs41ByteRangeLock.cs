namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// One granted byte-range lock. <see cref="End"/> is exclusive; a lock to end of file has End == ulong.MaxValue.
    /// </summary>
    internal sealed class Nfs41ByteRangeLock
    {
        internal Nfs41ByteRangeLock(ulong offset, ulong end, bool exclusive)
        {
            Offset = offset;
            End = end;
            Exclusive = exclusive;
        }

        internal ulong Offset { get; }

        internal ulong End { get; }

        internal bool Exclusive { get; }

        internal ulong Length => End == ulong.MaxValue ? ulong.MaxValue : End - Offset;

        internal bool Overlaps(ulong offset, ulong end)
        {
            return Offset < end && offset < End;
        }
    }
}
