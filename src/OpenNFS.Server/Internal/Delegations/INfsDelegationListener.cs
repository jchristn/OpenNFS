namespace OpenNFS.Server.Internal.Delegations
{
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Delegations;

    /// <summary>
    /// A protocol listener (NFSv4.0, or NFSv4.1 and NFSv4.2) that holds delegations and can recall them for a change made
    /// outside it. Implementations must be thread safe.
    /// </summary>
    internal interface INfsDelegationListener
    {
        /// <summary>
        /// Marks every delegation this listener holds on the file for recall and starts the recalls.
        /// </summary>
        /// <param name="target">The file.</param>
        /// <param name="reason">Why; <see cref="NfsDelegationRecallReason.Read"/> recalls write delegations only.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of delegations still outstanding on the file.</returns>
        Task<int> RecallForExternalChangeAsync(NfsFileHandleTarget target, NfsDelegationRecallReason reason, CancellationToken cancellationToken);

        /// <summary>
        /// Reads the recall requests other instances left in the state store and starts those recalls.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the requests are processed.</returns>
        Task ProcessRemoteRecallRequestsAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Runs one pass of callback probes, recalls, and revocations now, and waits for it.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes after the pass.</returns>
        Task RunOnceAsync(CancellationToken cancellationToken);
    }
}
