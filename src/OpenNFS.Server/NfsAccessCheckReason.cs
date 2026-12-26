namespace OpenNFS.Server
{
    /// <summary>
    /// The protocol operation that asks a host which rights the caller has.
    /// </summary>
    public enum NfsAccessCheckReason
    {
        /// <summary>The client asked with ACCESS. The answer is advice: the operations that follow are checked by the host again.</summary>
        Access = 0,

        /// <summary>
        /// The client opens an existing file (NFSv4 OPEN). The OPEN is refused unless every requested right is granted.
        /// </summary>
        Open = 1,

        /// <summary>
        /// The client reclaims, after a server restart, a file it had open (NFSv4 OPEN with CLAIM_PREVIOUS). The open was
        /// allowed before the restart; refusing it now takes the file away from a running program.
        /// </summary>
        ReclaimOpen = 2,

        /// <summary>
        /// The client mounts an export over the MOUNT protocol (NFSv3), and the object is the export's root. The mount is
        /// refused when no right is granted. Clients mount as root, whoever uses the mount later.
        /// </summary>
        Mount = 3,
    }
}
