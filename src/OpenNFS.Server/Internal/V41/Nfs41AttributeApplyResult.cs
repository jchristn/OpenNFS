namespace OpenNFS.Server.Internal.V41
{
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The outcome of applying settable attributes: the status and the attribute ids actually set.
    /// </summary>
    internal sealed class Nfs41AttributeApplyResult
    {
        internal Nfs41AttributeApplyResult(nfsstat4 status, IReadOnlyList<int> setAttributeIds)
        {
            Status = status;
            SetAttributeIds = setAttributeIds;
        }

        internal nfsstat4 Status { get; }

        internal IReadOnlyList<int> SetAttributeIds { get; }
    }
}
