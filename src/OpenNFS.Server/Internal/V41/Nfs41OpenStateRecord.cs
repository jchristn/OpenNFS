namespace OpenNFS.Server.Internal.V41
{
    using System.Collections.Generic;

    /// <summary>
    /// The open state for a client ID, open-owner and file triple, with its share reservation (RFC 8881 9.7).
    /// </summary>
    internal sealed class Nfs41OpenStateRecord : Nfs41StateRecord
    {
        internal Nfs41OpenStateRecord(byte[] other, Nfs41OpenOwnerRecord owner, string fileKey, Nfs41ResolvedHandle handle)
            : base(Nfs41StateKind.Open, other, owner.Client, fileKey)
        {
            Owner = owner;
            Handle = handle;
        }

        internal Nfs41OpenOwnerRecord Owner { get; }

        internal Nfs41ResolvedHandle Handle { get; set; }

        /// <summary>Union of the share_access bits of every OPEN folded into this state.</summary>
        internal uint ShareAccess { get; set; }

        /// <summary>Union of the share_deny bits of every OPEN folded into this state.</summary>
        internal uint ShareDeny { get; set; }

        /// <summary>Bitmask (bit = 1 &lt;&lt; access) of every share_access value used by an OPEN of this state.</summary>
        internal uint AccessHistory { get; set; }

        /// <summary>Bitmask (bit = 1 &lt;&lt; deny) of every share_deny value used by an OPEN of this state.</summary>
        internal uint DenyHistory { get; set; }

        internal List<Nfs41LockStateRecord> LockStates { get; } = new List<Nfs41LockStateRecord>();
    }
}
