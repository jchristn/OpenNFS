namespace OpenNFS.Protocol.V40.State
{
    /// <summary>
    /// A write delegation another client holds, as GETATTR needs it for CB_GETATTR (RFC 7530 Section 10.4.3).
    /// </summary>
    internal sealed class Nfs40WriteDelegationSnapshot
    {
        internal Nfs40WriteDelegationSnapshot(
            string tokenKey,
            ulong clientId,
            byte[] fileHandle,
            ulong grantChange,
            ulong reportedChange,
            bool modified,
            bool recallRequested)
        {
            TokenKey = tokenKey;
            ClientId = clientId;
            FileHandle = Nfs40StateManager.CloneBytes(fileHandle);
            GrantChange = grantChange;
            ReportedChange = reportedChange;
            Modified = modified;
            RecallRequested = recallRequested;
        }

        internal string TokenKey { get; }

        internal ulong ClientId { get; }

        internal byte[] FileHandle { get; }

        internal ulong GrantChange { get; }

        internal ulong ReportedChange { get; }

        internal bool Modified { get; }

        internal bool RecallRequested { get; }
    }
}
