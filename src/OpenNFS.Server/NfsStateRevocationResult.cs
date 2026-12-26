namespace OpenNFS.Server
{
    /// <summary>
    /// What a revocation took away from NFSv4 clients in the memory of this server.
    /// </summary>
    public sealed class NfsStateRevocationResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateRevocationResult"/> class.
        /// </summary>
        /// <param name="opens">The number of opens.</param>
        /// <param name="locks">The number of lock stateids; one covers every range a lock owner holds on a file.</param>
        /// <param name="delegations">The number of delegations.</param>
        public NfsStateRevocationResult(int opens, int locks, int delegations)
        {
            Opens = opens;
            Locks = locks;
            Delegations = delegations;
        }

        /// <summary>
        /// Gets the number of opens revoked.
        /// </summary>
        public int Opens { get; }

        /// <summary>
        /// Gets the number of lock stateids revoked. One covers every range a lock owner holds on a file.
        /// </summary>
        public int Locks { get; }

        /// <summary>
        /// Gets the number of delegations revoked.
        /// </summary>
        public int Delegations { get; }

        /// <summary>
        /// Gets a value indicating whether anything was revoked. False means that this server does not hold the state: it is
        /// gone already, or another instance serves the client.
        /// </summary>
        public bool Any => Opens + Locks + Delegations > 0;
    }
}
