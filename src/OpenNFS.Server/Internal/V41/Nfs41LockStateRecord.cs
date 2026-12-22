namespace OpenNFS.Server.Internal.V41
{
    using System.Collections.Generic;

    /// <summary>
    /// The byte-range lock state for one lock-owner on one open file (RFC 8881 Section 9.1.2).
    /// </summary>
    internal sealed class Nfs41LockStateRecord : Nfs41StateRecord
    {
        internal Nfs41LockStateRecord(byte[] other, Nfs41LockOwnerRecord owner, Nfs41OpenStateRecord openState)
            : base(Nfs41StateKind.Lock, other, owner.Client, openState.FileKey)
        {
            Owner = owner;
            OpenState = openState;
        }

        internal Nfs41LockOwnerRecord Owner { get; }

        internal Nfs41OpenStateRecord OpenState { get; }

        internal List<Nfs41ByteRangeLock> Locks { get; } = new List<Nfs41ByteRangeLock>();
    }
}
