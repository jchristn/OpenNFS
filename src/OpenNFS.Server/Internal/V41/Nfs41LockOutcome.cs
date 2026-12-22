namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The result of a LOCK, LOCKT or LOCKU state transition.
    /// </summary>
    internal sealed class Nfs41LockOutcome
    {
        internal Nfs41LockOutcome(nfsstat4 status, stateid4? stateId, Nfs41LockConflictInfo? conflict)
        {
            Status = status;
            StateId = stateId;
            Conflict = conflict;
        }

        internal nfsstat4 Status { get; }

        internal stateid4? StateId { get; }

        internal Nfs41LockConflictInfo? Conflict { get; }
    }
}
