namespace OpenNFS.Server.State
{
    /// <summary>
    /// Builds the stable client identities reclaim records are keyed by (<see cref="NfsStateClient.Identity"/>,
    /// <see cref="NfsStateReclaimOpen.Identity"/>).
    /// </summary>
    public static class NfsStateClientIdentities
    {
        /// <summary>
        /// The prefix of an NFSv4.0 client identity, followed by the hex of the client's <c>nfs_client_id4</c> id string.
        /// </summary>
        public const string Nfs40Prefix = "nfs4.0:";

        /// <summary>
        /// The prefix of an NLM client identity, followed by the NLM <c>caller_name</c>.
        /// </summary>
        public const string NlmPrefix = "nlm:";

        /// <summary>
        /// Returns the identity of an NLM client (and of the NFSv3 client on the same host, whose AUTH_SYS machine name the
        /// Linux client sets to the same node name): <see cref="NlmPrefix"/> followed by the caller name.
        /// </summary>
        /// <param name="callerName">The NLM caller name or AUTH_SYS machine name.</param>
        /// <returns>The identity.</returns>
        /// <exception cref="System.ArgumentException">Thrown when <paramref name="callerName"/> is null, empty, or whitespace.</exception>
        public static string CreateNlm(string callerName)
        {
            return NlmPrefix + NfsStateGuard.RequireText(callerName, nameof(callerName));
        }
    }
}
