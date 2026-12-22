namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Pluggable store for the lock and open state that several OpenNFS server instances share when they run as a
    /// cluster behind a load balancer: client records, open owners and opens with their share reservations, lock
    /// owners and byte-range locks, delegations, reclaim records, and the cluster grace period.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every server instance keeps its protocol state (stateids, sequence ids, callback information) in memory and
    /// writes what other instances must see to this store. The default, <see cref="InMemoryNfsStateStore"/>, keeps
    /// everything in process. A cluster supplies one implementation backed by shared storage to every instance.
    /// See <c>docs/clustering.md</c>.
    /// </para>
    /// <para>
    /// Implementations must be thread safe. <see cref="TryAddOpenAsync"/>, <see cref="TryAcquireLockAsync"/>, and
    /// <see cref="TryAddDelegationAsync"/> must check for conflicts and record the new state as one atomic step across
    /// every instance that shares the store: of two conflicting requests racing on two instances, exactly one may
    /// succeed. Records of a client whose <see cref="NfsStateClient.ExpiresUtc"/> has passed must not count in
    /// conflict checks. Records whose client key has no <see cref="NfsStateClient"/> (NLM locks) never expire.
    /// </para>
    /// <para>
    /// Exceptions thrown by an implementation propagate to the protocol layer, which fails the request.
    /// </para>
    /// </remarks>
    public interface INfsStateStore
    {
        /// <summary>
        /// Creates or replaces a client record.
        /// </summary>
        /// <param name="client">The client record.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the record is stored.</returns>
        Task UpsertClientAsync(NfsStateClient client, CancellationToken cancellationToken);

        /// <summary>
        /// Returns every client record with the given identity, across all instances.
        /// </summary>
        /// <param name="identity">The stable client identity.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The matching records; empty when there are none.</returns>
        Task<IReadOnlyList<NfsStateClient>> FindClientsAsync(string identity, CancellationToken cancellationToken);

        /// <summary>
        /// Removes a client record and every open, byte-range lock, lock owner, and delegation that names it.
        /// Removing an unknown client is not an error.
        /// </summary>
        /// <param name="clientKey">The client key.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the client's state is removed.</returns>
        Task RemoveClientAsync(string clientKey, CancellationToken cancellationToken);

        /// <summary>
        /// Removes every client whose lease has ended at <paramref name="now"/>, with all of its state (RFC 7530 section 9.6.3).
        /// </summary>
        /// <param name="now">The current time.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The removed client records.</returns>
        Task<IReadOnlyList<NfsStateClient>> RemoveExpiredClientsAsync(DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Atomically checks an open against recorded share reservations and delegations and, when nothing conflicts,
        /// records it. Opens by the same open owner (same client key and owner key) never conflict with each other.
        /// </summary>
        /// <param name="open">The open to record.</param>
        /// <param name="scope">Which instances' state the check considers.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The outcome; on a delegation conflict the conflicting delegation is marked recall-requested.</returns>
        Task<NfsStateOpenResult> TryAddOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Checks an open the same way as <see cref="TryAddOpenAsync"/> without recording it.
        /// </summary>
        /// <param name="open">The candidate open.</param>
        /// <param name="scope">Which instances' state the check considers.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The outcome.</returns>
        Task<NfsStateOpenResult> CheckOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Narrows the share access and deny bits of a recorded open (OPEN_DOWNGRADE). Unknown keys are ignored.
        /// </summary>
        /// <param name="openKey">The open key.</param>
        /// <param name="shareAccess">The new share access bits.</param>
        /// <param name="shareDeny">The new share deny bits.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the open is updated.</returns>
        Task UpdateOpenAsync(string openKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken);

        /// <summary>
        /// Removes a recorded open (CLOSE). Unknown keys are ignored.
        /// </summary>
        /// <param name="openKey">The open key.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the open is removed.</returns>
        Task RemoveOpenAsync(string openKey, CancellationToken cancellationToken);

        /// <summary>
        /// Atomically checks a byte-range lock against recorded locks and, when nothing conflicts, records it with POSIX
        /// semantics: the owner's existing locks over the range are replaced, splitting them where needed.
        /// </summary>
        /// <param name="lockRequest">The lock to record.</param>
        /// <param name="scope">Which instances' locks the check considers.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The outcome, naming a conflicting lock when refused.</returns>
        Task<NfsStateLockResult> TryAcquireLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Checks a byte-range lock the same way as <see cref="TryAcquireLockAsync"/> without recording it (NLM TEST, LOCKT).
        /// </summary>
        /// <param name="lockRequest">The candidate lock.</param>
        /// <param name="scope">Which instances' locks the check considers.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The outcome.</returns>
        Task<NfsStateLockResult> TestLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Releases the owner's locks over the given range, splitting partially covered locks. Releasing a range the
        /// owner does not hold is not an error.
        /// </summary>
        /// <param name="lockRequest">The owner and range to release; <see cref="NfsStateLock.Exclusive"/> is ignored.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the range is released.</returns>
        Task ReleaseLockAsync(NfsStateLock lockRequest, CancellationToken cancellationToken);

        /// <summary>
        /// Records that an NFSv4 lock owner holds locks on a file. Recording an existing owner is not an error.
        /// </summary>
        /// <param name="lockOwner">The lock owner.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the owner is recorded.</returns>
        Task UpsertLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken);

        /// <summary>
        /// Removes a lock-owner record. Unknown owners are ignored.
        /// </summary>
        /// <param name="lockOwner">The lock owner.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the owner is removed.</returns>
        Task RemoveLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken);

        /// <summary>
        /// Atomically decides whether a delegation may be granted and, when it may, records it. A store must refuse
        /// when a client of another instance holds state on the file that conflicts with the delegation: for a read
        /// delegation, an open with write access or a read deny, an exclusive lock, or a write delegation; for a write
        /// delegation, any open, lock, or delegation.
        /// </summary>
        /// <param name="delegation">The delegation to record.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the delegation was recorded; false when it must not be granted.</returns>
        Task<bool> TryAddDelegationAsync(NfsStateDelegation delegation, DateTimeOffset now, CancellationToken cancellationToken);

        /// <summary>
        /// Removes a recorded delegation (DELEGRETURN, CLOSE, or lease expiry). Unknown keys are ignored.
        /// </summary>
        /// <param name="delegationKey">The delegation key.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the delegation is removed.</returns>
        Task RemoveDelegationAsync(string delegationKey, CancellationToken cancellationToken);

        /// <summary>
        /// Returns the delegations granted through <paramref name="instanceId"/> that another instance has asked to
        /// be recalled because of a conflicting open.
        /// </summary>
        /// <param name="instanceId">The granting instance.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The delegations with a pending recall request; empty when there are none.</returns>
        Task<IReadOnlyList<NfsStateDelegation>> GetRecallRequestsAsync(string instanceId, CancellationToken cancellationToken);

        /// <summary>
        /// Returns the current grace period record, or null when no grace period was started or the last one was ended.
        /// The caller decides whether it is still active with <see cref="NfsGracePeriod.IsActive"/>.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The grace period record or null.</returns>
        Task<NfsGracePeriod?> GetGracePeriodAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Starts a grace period, or extends the current one, and captures the state of the instances named in the
        /// request as reclaim records (see <see cref="NfsGraceRequest.InstanceIds"/>). When the previous grace period has
        /// already ended, its unused reclaim records are discarded first (RFC 7530 section 9.6.3.4.2: a client that did
        /// not reclaim in one grace period must not reclaim in the next). The returned record has a new generation.
        /// </summary>
        /// <param name="request">The grace request.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The resulting grace period.</returns>
        Task<NfsGracePeriod> BeginGraceAsync(NfsGraceRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Ends the grace period when <paramref name="generation"/> is still the current generation, and discards
        /// every reclaim record. Ending a stale generation does nothing.
        /// </summary>
        /// <param name="generation">The generation the caller observed.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the grace period was ended by this call.</returns>
        Task<bool> EndGraceAsync(long generation, CancellationToken cancellationToken);

        /// <summary>
        /// Returns true when the client identity held an open by this owner on this file with exactly this share
        /// access and deny when its state was captured.
        /// </summary>
        /// <param name="identity">The stable client identity.</param>
        /// <param name="ownerKey">The open-owner key.</param>
        /// <param name="fileKey">The file key.</param>
        /// <param name="shareAccess">The share access bits being reclaimed.</param>
        /// <param name="shareDeny">The share deny bits being reclaimed.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when a matching reclaim record exists.</returns>
        Task<bool> HasReclaimableOpenAsync(string identity, string ownerKey, string fileKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken);

        /// <summary>
        /// Returns true when the client identity had this lock owner holding locks on this file when its state was captured.
        /// </summary>
        /// <param name="identity">The stable client identity.</param>
        /// <param name="ownerKey">The lock-owner key.</param>
        /// <param name="fileKey">The file key.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when a matching reclaim record exists.</returns>
        Task<bool> HasReclaimableLockAsync(string identity, string ownerKey, string fileKey, CancellationToken cancellationToken);

        /// <summary>
        /// Discards the reclaim records of one client identity, because the client finished reclaiming
        /// (NFSv4.1 RECLAIM_COMPLETE, RFC 8881 section 18.51) or must not reclaim any more.
        /// </summary>
        /// <param name="identity">The stable client identity.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of client identities that still have reclaim records.</returns>
        Task<int> CompleteReclaimAsync(string identity, CancellationToken cancellationToken);

        /// <summary>
        /// Returns true when, during an active grace period, I/O on a file could conflict with state that a client may
        /// still reclaim. The server then refuses the I/O with <c>NFS4ERR_GRACE</c> (NFSv4.0) or <c>NFS3ERR_JUKEBOX</c>
        /// (NFSv3). RFC 7530 section 9.6.2 (and RFC 8881 section 8.4.2) let a server process READ and WRITE during the
        /// grace period only when it can show that no lock or share reservation reclaimed later would have prevented
        /// them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A reclaim record of another client conflicts when it is a share reservation that denies the access (deny read
        /// for <see cref="NfsStateIoKind.Read"/>, deny write for <see cref="NfsStateIoKind.Write"/>), or a byte-range lock
        /// that overlaps the range and is exclusive, or any lock when the I/O is a write. Byte-range locks are advisory
        /// to OpenNFS itself, but the host's file system may enforce them. Records of the requesting client do not
        /// conflict.
        /// </para>
        /// <para>
        /// To answer exactly, a store must keep the ranges of the locks it captures in
        /// <see cref="BeginGraceAsync"/>, including NLM locks (identity <see cref="NfsStateClientIdentities.CreateNlm"/>).
        /// The default implementation keeps no such records. It returns true for any I/O while the grace period is
        /// active, which is the conservative behavior RFC 7530 section 9.6.2 describes as "the easiest method".
        /// </para>
        /// </remarks>
        /// <param name="fileKey">The file key (see <see cref="NfsStateFileKeys"/>).</param>
        /// <param name="requesterIdentity">The stable identity of the requesting client, or null when it is not known.</param>
        /// <param name="kind">Whether the I/O reads or writes.</param>
        /// <param name="offset">The first byte of the I/O.</param>
        /// <param name="length">The number of bytes, or 0 for every byte from <paramref name="offset"/> to the end of the file.</param>
        /// <param name="now">The current time, used to decide whether the grace period is active.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the I/O must be refused.</returns>
        async Task<bool> HasReclaimableConflictAsync(
            string fileKey,
            string? requesterIdentity,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            NfsGracePeriod? grace = await GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            return grace is not null && grace.IsActive(now);
        }
    }
}
