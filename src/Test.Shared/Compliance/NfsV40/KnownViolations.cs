namespace Test.Shared.Compliance
{
    /// <summary>
    /// Skip reasons for NFSv4.0 compliance cases that show a violation in code this slice may not change. Each names the
    /// RFC 7530 section, what the server does, and where the fix belongs.
    /// </summary>
    internal static class KnownViolations
    {
        /// <summary>SETCLIENTID from another principal.</summary>
        internal const string ClientIdInUse =
            "Known violation of RFC 7530 16.33.5: SETCLIENTID for a client string confirmed by another principal (AUTH_SYS uid) succeeds instead of NFS4ERR_CLID_INUSE; the state manager does not record the principal of a client record.";

        /// <summary>Open-owner seqid on errors and replays.</summary>
        internal const string OpenOwnerSeqid =
            "Known violation of RFC 7530 9.1.7: errors OPEN detects before the state manager (for example NFS4ERR_NOENT, NFS4ERR_ISDIR, NFS4ERR_EXIST) do not advance the open-owner seqid, and a replay of the last request (r == L) is answered NFS4ERR_BAD_SEQID instead of the stored reply.";
    }
}
