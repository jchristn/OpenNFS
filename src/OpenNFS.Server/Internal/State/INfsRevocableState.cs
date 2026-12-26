namespace OpenNFS.Server.Internal.State
{
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A protocol service that holds NFSv4 opens and locks an administrator may take away.
    /// </summary>
    internal interface INfsRevocableState
    {
        /// <summary>
        /// Revokes state in memory, in the state store and with the host's lock manager.
        /// </summary>
        /// <param name="revocation">What to revoke.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>What was revoked.</returns>
        Task<NfsStateRevocationResult> RevokeAsync(NfsStateRevocation revocation, CancellationToken cancellationToken);
    }
}
