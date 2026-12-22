namespace Test.Shared
{
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Result of an OPEN (and OPEN_CONFIRM when required) issued by <see cref="ClusterStateV40Client"/>.
    /// </summary>
    internal sealed class ClusterStateOpenOutcome
    {
        internal ClusterStateOpenOutcome(nfsstat4 status, stateid4? stateId)
        {
            Status = status;
            StateId = stateId;
        }

        internal nfsstat4 Status { get; }

        internal stateid4? StateId { get; }
    }
}
