namespace OpenNFS.Server.State
{
    /// <summary>
    /// Describes why a cluster-wide grace period was started.
    /// </summary>
    public enum NfsGraceReason
    {
        /// <summary>
        /// A server instance restarted and lost its in-memory state (RFC 7530 section 9.6.2).
        /// </summary>
        InstanceRestarted = 0,

        /// <summary>
        /// A server instance failed; its clients may fail over to surviving instances and reclaim there.
        /// </summary>
        InstanceFailed = 1,

        /// <summary>
        /// The host started a grace period for another reason (for example a planned failover).
        /// </summary>
        Administrative = 2,
    }
}
