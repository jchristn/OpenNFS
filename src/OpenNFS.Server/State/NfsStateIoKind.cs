namespace OpenNFS.Server.State
{
    /// <summary>
    /// The kind of I/O checked against reclaim records during a grace period
    /// (see <see cref="INfsStateStore.HasReclaimableConflictAsync"/>).
    /// </summary>
    public enum NfsStateIoKind
    {
        /// <summary>
        /// A read (NFSv4 READ, NFSv3 READ).
        /// </summary>
        Read = 0,

        /// <summary>
        /// A write or a size change (NFSv4 WRITE, SETATTR of size, and the NFSv3 equivalents).
        /// </summary>
        Write = 1,
    }
}
