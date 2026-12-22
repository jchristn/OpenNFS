namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// The conflicting lock reported in LOCK4denied (RFC 8881 Section 18.10.3).
    /// </summary>
    internal sealed class Nfs41LockConflictInfo
    {
        internal Nfs41LockConflictInfo(ulong clientId, byte[] owner, ulong offset, ulong length, bool exclusive)
        {
            ClientId = clientId;
            Owner = owner;
            Offset = offset;
            Length = length;
            Exclusive = exclusive;
        }

        internal ulong ClientId { get; }

        internal byte[] Owner { get; }

        internal ulong Offset { get; }

        internal ulong Length { get; }

        internal bool Exclusive { get; }
    }
}
