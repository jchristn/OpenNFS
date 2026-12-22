namespace Test.Shared
{
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Result of a LOCK, LOCKT, or LOCKU issued by <see cref="ClusterStateV40Client"/>.
    /// </summary>
    internal sealed class ClusterStateLockOutcome
    {
        internal ClusterStateLockOutcome(nfsstat4 status, stateid4? lockStateId, LOCK4denied? denied)
        {
            Status = status;
            LockStateId = lockStateId;
            Denied = denied;
        }

        internal nfsstat4 Status { get; }

        internal stateid4? LockStateId { get; }

        internal LOCK4denied? Denied { get; }
    }
}
