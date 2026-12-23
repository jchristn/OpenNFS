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
        /// Gets a value indicating whether this listener holds any delegation now.
        /// </summary>
        bool HoldsDelegations { get; }

        /// <summary>
        /// Marks every delegation this listener holds on the file for recall and starts the recalls.
        /// </summary>
        /// <param name="target">The file.</param>
        /// <param name="reason">Why; <see cref="NfsDelegationRecallReason.Read"/> recalls write delegations only.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of delegations still outstanding on the file.</returns>
        Task<int> RecallForExternalChangeAsync(NfsFileHandleTarget target, NfsDelegationRecallReason reason, CancellationToken cancellationToken);

        /// <summary>
        /// Recalls the delegations this listener holds on the file that conflict with an operation another listener of
        /// the same server is about to perform for one of its clients (RFC 7530 10.4.4, RFC 8881 10.4.4).
        /// </summary>
        /// <param name="target">The file.</param>
        /// <param name="writeDelegationsOnly">True when the operation only reads the file, so read delegations stay.</param>
        /// <param name="reason">Why.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of conflicting delegations still outstanding on the file.</returns>
        Task<int> RecallForOtherListenerAsync(NfsFileHandleTarget target, bool writeDelegationsOnly, NfsDelegationRecallReason reason, CancellationToken cancellationToken);

        /// <summary>
        /// Gets a value indicating whether this listener's clients hold opens, locks, or delegations on the file that a
        /// delegation of <paramref name="kind"/> granted by another listener of the same server would conflict with.
        /// </summary>
        /// <param name="target">The file.</param>
        /// <param name="kind">The delegation the other listener is about to grant.</param>
        /// <returns>True when the grant would conflict.</returns>
        bool ConflictsWithGrant(NfsFileHandleTarget target, NfsDelegationKind kind);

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
