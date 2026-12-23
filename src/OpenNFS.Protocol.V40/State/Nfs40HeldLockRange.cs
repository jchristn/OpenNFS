namespace OpenNFS.Protocol.V40.State
{
    /// <summary>
    /// One byte range a lock stateid holds, as inclusive first and last byte offsets (RFC 7530 Section 9.2).
    /// </summary>
    internal sealed class Nfs40HeldLockRange
    {
        internal Nfs40HeldLockRange(ulong firstByte, ulong lastByte, bool exclusive)
        {
            FirstByte = firstByte;
            LastByte = lastByte;
            Exclusive = exclusive;
        }

        internal ulong FirstByte { get; }

        internal ulong LastByte { get; }

        internal bool Exclusive { get; }
    }
}
