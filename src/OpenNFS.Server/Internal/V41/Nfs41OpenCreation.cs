namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The file an OPEN resolved or created, the attributes set while creating it, and any pending truncation.
    /// </summary>
    internal sealed class Nfs41OpenCreation
    {
        internal Nfs41OpenCreation(
            nfsstat4 status,
            Nfs41ResolvedHandle? handle,
            bool created,
            IReadOnlyList<int> setAttributeIds,
            Nfs41SetAttributeUpdate? truncateUpdate)
        {
            Status = status;
            Handle = handle;
            Created = created;
            SetAttributeIds = setAttributeIds;
            TruncateUpdate = truncateUpdate;
        }

        internal nfsstat4 Status { get; }

        internal Nfs41ResolvedHandle? Handle { get; }

        internal bool Created { get; }

        internal IReadOnlyList<int> SetAttributeIds { get; }

        internal Nfs41SetAttributeUpdate? TruncateUpdate { get; }

        internal static Nfs41OpenCreation Failure(nfsstat4 status)
        {
            return new Nfs41OpenCreation(status, null, false, Array.Empty<int>(), null);
        }
    }
}
