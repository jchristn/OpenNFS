namespace OpenNFS.Server.State
{
    /// <summary>
    /// Selects which recorded state a state-store conflict check considers.
    /// </summary>
    public enum NfsStateConflictScope
    {
        /// <summary>
        /// Only state recorded by other server instances is considered. The calling instance remains
        /// authoritative for its own state (its in-memory NFSv4.0 state manager and the host
        /// <see cref="Abstractions.Capabilities.INfsLocking"/> implementation detect local conflicts).
        /// This is the default and keeps single-instance behavior identical to a server without a shared store.
        /// </summary>
        OtherInstances = 0,

        /// <summary>
        /// State recorded by every instance, including the calling instance, is considered. Use this when the
        /// host lock manager does not detect conflicts itself and the store is the only lock authority.
        /// </summary>
        AllInstances = 1,
    }
}
