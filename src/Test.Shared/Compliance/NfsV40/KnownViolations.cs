namespace Test.Shared.Compliance
{
    /// <summary>
    /// Skip reasons for NFSv4.0 compliance cases that show a violation in code this slice may not change. Each names the
    /// RFC 7530 section, what the server does, and where the fix belongs.
    /// </summary>
    internal static class KnownViolations
    {
        /// <summary>fileid and numlinks of hard links.</summary>
        internal const string HardLinkFileId =
            "Known violation of RFC 7530 5.8.2.6 and 5.8.2.21: the NFSv4.0 fileid is a hash of the source path (Nfs40AttributeSupport.CreateFileId) because LocalNfsFileSystem supplies no stable identity, so two hard links to one file report different fileids; numlinks is 1 for every file because Nfs40AttributeEncoder.CreateLinkCount ignores NfsPathInfo.LinkCount. The fixes belong in LocalNfsFileSystem or Nfs40AttributeSupport, and Nfs40AttributeEncoder, which this slice may not change.";

        /// <summary>The callback program.</summary>
        internal const string NoCallbacks =
            "Known gap (RFC 7530 10.2, 10.4.1, 17, 18): the server never calls the client's callback program. It grants delegations only when the host implements INfsDelegations and recalls them through INfsDelegations.RecallDelegationAsync, not CB_RECALL over the callback path from SETCLIENTID, so CB_NULL, CB_COMPOUND, CB_GETATTR, CB_RECALL and CB_ILLEGAL are not implemented. Without a delegation host the server grants no delegations, which needs no callback path (case NoCallbackPathNeeded).";

        /// <summary>GETATTR with an unsupported attribute.</summary>
        internal const string GetAttrUnsupported =
            "Known violation of RFC 7530 16.7.4: GETATTR that requests an attribute the server does not support fails with NFS4ERR_ATTRNOTSUPP instead of omitting it from the reply bitmap. The request bitmap is checked in Nfs40AttributeEncoder, which this slice may not change.";

        /// <summary>SETCLIENTID from another principal.</summary>
        internal const string ClientIdInUse =
            "Known violation of RFC 7530 16.33.5: SETCLIENTID for a client string confirmed by another principal (AUTH_SYS uid) succeeds instead of NFS4ERR_CLID_INUSE; the state manager does not record the principal of a client record.";

        /// <summary>Open-owner seqid on errors and replays.</summary>
        internal const string OpenOwnerSeqid =
            "Known violation of RFC 7530 9.1.7: errors OPEN detects before the state manager (for example NFS4ERR_NOENT, NFS4ERR_ISDIR, NFS4ERR_EXIST) do not advance the open-owner seqid, and a replay of the last request (r == L) is answered NFS4ERR_BAD_SEQID instead of the stored reply.";
    }
}
