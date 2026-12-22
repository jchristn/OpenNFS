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

        /// <summary>READ with an unknown stateid.</summary>
        internal const string ReadUnknownStateId =
            "Known violation of RFC 7530 9.1.4 and 16.23: READ and SETATTR accept a stateid the server never issued, and a stateid whose seqid is older than the current one, instead of NFS4ERR_BAD_STATEID and NFS4ERR_OLD_STATEID (the NFSv4.0 READ and SETATTR paths do not validate the stateid against the state manager); after a lease expires its stateids also stay usable (case LeaseExpiry).";

        /// <summary>WRITE with the anonymous stateid.</summary>
        internal const string WriteAnonymousStateId =
            "Known violation of RFC 7530 9.1.4.3: WRITE with the anonymous special stateid fails with NFS4ERR_BAD_STATEID; with no conflicting share reservation or mandatory lock it must be allowed.";

        /// <summary>SETCLIENTID from another principal.</summary>
        internal const string ClientIdInUse =
            "Known violation of RFC 7530 16.33.5: SETCLIENTID for a client string confirmed by another principal (AUTH_SYS uid) succeeds instead of NFS4ERR_CLID_INUSE; the state manager does not record the principal of a client record.";

        /// <summary>Open-owner seqid on errors and replays.</summary>
        internal const string OpenOwnerSeqid =
            "Known violation of RFC 7530 9.1.7: errors OPEN detects before the state manager (for example NFS4ERR_NOENT, NFS4ERR_ISDIR, NFS4ERR_EXIST) do not advance the open-owner seqid, and a replay of the last request (r == L) is answered NFS4ERR_BAD_SEQID instead of the stored reply.";

        /// <summary>OPEN_CONFIRM on a directory.</summary>
        internal const string OpenConfirmFileHandle =
            "Known violation of RFC 7530 16.18: OPEN_CONFIRM does not check the current filehandle, so it succeeds with a directory as the current filehandle instead of NFS4ERR_ISDIR.";

        /// <summary>OPEN_DOWNGRADE with an older stateid.</summary>
        internal const string DowngradeOldStateId =
            "Known violation of RFC 7530 9.1.4.2: OPEN_DOWNGRADE and CLOSE with a stateid whose seqid is older than the current one fail with NFS4ERR_BAD_STATEID instead of NFS4ERR_OLD_STATEID.";

        /// <summary>CLOSE, OPEN_CONFIRM and OPEN_DOWNGRADE without a filehandle.</summary>
        internal const string StateOperationsFileHandle =
            "Known violation of RFC 7530 16.2, 16.18 and 16.19: CLOSE, OPEN_CONFIRM and OPEN_DOWNGRADE succeed without a current filehandle instead of NFS4ERR_NOFILEHANDLE, and a closed stateid stays usable for READ. The server is not tightened here because OpenNFS.Client CloseV40Async and DowngradeOpenV40Async (and the OPEN_CONFIRM overload without a handle) send no PUTFH; both sides need to change together.";

        /// <summary>LOCK open mode and LOCKU stateid age.</summary>
        internal const string LockOpenModeAndOldStateId =
            "Known violation of RFC 7530 16.10.4 and 9.1.4.2: a WRITE_LT lock under an open for read only is granted instead of NFS4ERR_OPENMODE, and LOCKU with a lock stateid older than the current one is NFS4ERR_BAD_STATEID instead of NFS4ERR_OLD_STATEID.";
    }
}
