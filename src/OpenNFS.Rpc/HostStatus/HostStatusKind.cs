namespace OpenNFS.Rpc.HostStatus
{
    /// <summary>
    /// A status a host callback chose for the protocol request it served, by throwing an <see cref="IHostStatusException"/>.
    /// </summary>
    internal enum HostStatusKind
    {
        /// <summary>
        /// The host chose nothing; the library maps the outcome itself.
        /// </summary>
        None = 0,

        /// <summary>
        /// Try again later: NFS3ERR_JUKEBOX or NFS4ERR_DELAY.
        /// </summary>
        TryAgainLater = 1,

        /// <summary>
        /// Operation not permitted: NFS3ERR_PERM or NFS4ERR_PERM.
        /// </summary>
        NotPermitted = 2,
    }
}
