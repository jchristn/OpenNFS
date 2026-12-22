namespace OpenNFS.Server.State
{
    /// <summary>
    /// Describes why a state-store open check was refused.
    /// </summary>
    public enum NfsStateConflictKind
    {
        /// <summary>
        /// No conflict: the open was recorded or would be allowed.
        /// </summary>
        None = 0,

        /// <summary>
        /// A share reservation held by another open owner conflicts (RFC 7530 section 9.9). NFSv4.0 maps this to
        /// <c>NFS4ERR_SHARE_DENIED</c>, or to <c>NFS4ERR_RECLAIM_CONFLICT</c> for a reclaim.
        /// </summary>
        ShareReservation = 1,

        /// <summary>
        /// A delegation held through another instance conflicts. NFSv4.0 maps this to <c>NFS4ERR_DELAY</c>
        /// (RFC 7530 section 10.4) and the store marks the delegation as recall-requested.
        /// </summary>
        Delegation = 2,
    }
}
