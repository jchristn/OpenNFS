namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// An OPEN applied to the local state but not yet recorded in the shared state store, with what is needed to undo it
    /// when the store reports a conflict with another instance.
    /// </summary>
    internal sealed class Nfs41OpenCommit
    {
        internal Nfs41OpenCommit(Nfs41OpenStateRecord record, bool isNew, uint previousAccess, uint previousDeny, uint previousAccessHistory, uint previousDenyHistory, uint previousSequenceId, Nfs41ResolvedHandle previousHandle)
        {
            ArgumentNullException.ThrowIfNull(record);
            ArgumentNullException.ThrowIfNull(previousHandle);
            Record = record;
            IsNew = isNew;
            PreviousAccess = previousAccess;
            PreviousDeny = previousDeny;
            PreviousAccessHistory = previousAccessHistory;
            PreviousDenyHistory = previousDenyHistory;
            PreviousSequenceId = previousSequenceId;
            PreviousHandle = previousHandle;
        }

        internal Nfs41OpenStateRecord Record { get; }

        internal bool IsNew { get; }

        internal uint PreviousAccess { get; }

        internal uint PreviousDeny { get; }

        internal uint PreviousAccessHistory { get; }

        internal uint PreviousDenyHistory { get; }

        internal uint PreviousSequenceId { get; }

        internal Nfs41ResolvedHandle PreviousHandle { get; }
    }
}
