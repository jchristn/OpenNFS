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

        /// <summary>
        /// Returns true when an open or a byte-range lock of any instance is recorded under the path-based file key of
        /// <paramref name="sourcePath"/> (<see cref="NfsStateFileKeys.Create(string, string)"/>) in any export. Before it
        /// removes or replaces a file, a server asks this to learn whether a client of another instance still holds the
        /// file open; such a file continues to exist until its last open is closed (RFC 7530 section 16.16, RFC 8881
        /// section 18.25).
        /// </summary>
        /// <remarks>
        /// The default implementation returns false, so a server sees only the opens of its own instance.
        /// </remarks>
        /// <param name="sourcePath">The host source path of the file.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when any open or lock refers to the file.</returns>
        Task<bool> HasStateForSourcePathAsync(string sourcePath, CancellationToken cancellationToken)
        {
            return Task.FromResult(false);
        }

        /// <summary>
        /// Moves every open, lock, lock owner, and delegation recorded under the path-based file key of
        /// <paramref name="fromSourcePath"/>, or of a path below it, to the same key under <paramref name="toSourcePath"/>,
        /// in every export, and records the move for <see cref="GetSourcePathMovesAsync"/>. A server calls this after it
        /// renames an object, and before it removes or replaces a file it keeps for its open clients, so the state keeps
        /// naming the object and not whatever later takes the old name. Identity keys
        /// (<see cref="NfsStateFileKeys.Create(NfsFileHandleIdentity)"/>) never change.
        /// </summary>
        /// <remarks>
        /// The default implementation does nothing. State recorded under the old path then keeps conflicting with a new
        /// object of that name until it is released, and other instances do not learn about the move.
        /// </remarks>
        /// <param name="fromSourcePath">The source path the state is recorded under.</param>
        /// <param name="toSourcePath">The source path to record it under.</param>
        /// <param name="instanceId">The instance making the move.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the state is moved.</returns>
        Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, string instanceId, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Returns the moves recorded by <see cref="MoveSourcePathStateAsync"/> with a sequence number greater than
        /// <paramref name="afterSequence"/>, oldest first. Each instance of a cluster reads them to move the open and lock
        /// state it keeps in memory, so its clients' stateids keep naming an object another instance renamed or kept
        /// after a removal. A store may forget old moves; an instance that falls further behind misses them.
        /// </summary>
        /// <remarks>
        /// The default implementation returns no moves.
        /// </remarks>
        /// <param name="afterSequence">The largest sequence number the caller has already applied, or 0.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The moves after <paramref name="afterSequence"/>.</returns>
        Task<IReadOnlyList<NfsStateSourcePathMove>> GetSourcePathMovesAsync(long afterSequence, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NfsStateSourcePathMove>>(Array.Empty<NfsStateSourcePathMove>());
        }

        /// <summary>
        /// Records a recall request for every delegation that another server instance granted on the file and that
        /// conflicts with a change about to be made through <paramref name="instanceId"/> or outside NFS (RFC 8881 Section
        /// 10.2: operations done outside the NFSv4 protocol must wait until conflicting delegations are returned or
        /// revoked). The granting instances find the requests with <see cref="GetRecallRequestsAsync"/>.
        /// </summary>
        /// <remarks>
        /// A <see cref="NfsStateIoKind.Read"/> change conflicts only with write delegations; a write conflicts with every
        /// delegation. Delegations of expired clients are ignored. The default implementation records nothing and returns
        /// an empty list, so a store that does not override it leaves remote delegations in force.
        /// </remarks>
        /// <param name="fileKey">The file key, as <see cref="NfsStateFileKeys"/> builds it.</param>
        /// <param name="instanceId">The instance making the change; its own delegations are not included.</param>
        /// <param name="kind">Whether the change reads or writes the file.</param>
        /// <param name="now">The current time, used to ignore expired clients.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The conflicting delegations of other instances, each now with a recall request.</returns>
        Task<IReadOnlyList<NfsStateDelegation>> RequestDelegationRecallAsync(string fileKey, string instanceId, NfsStateIoKind kind, DateTimeOffset now, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NfsStateDelegation>>(Array.Empty<NfsStateDelegation>());
        }

        /// <summary>
        /// Records, or refreshes, an NFSv3 client that must be told when its instance loses its lock state. A server calls this
        /// before it grants a client's first NLM lock, and again from time to time while the client goes on locking.
        /// </summary>
        /// <remarks>
        /// The default implementation records nothing, so no client is notified after a failure and NFSv3 clients neither
        /// reclaim their locks nor learn that they lost them. A store that overrides one of the monitored-client methods must
        /// override all of them. When this method throws, the lock is refused with <c>NLM4_DENIED_NOLOCKS</c>, as a Linux
        /// server refuses a lock of a client it cannot monitor.
        /// </remarks>
        /// <param name="client">The client.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the record is durable.</returns>
        Task UpsertMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Returns the monitored clients with an NLM caller name, across all instances.
        /// </summary>
        /// <remarks>The default implementation returns an empty list.</remarks>
        /// <param name="clientName">The caller name, or null for every monitored client.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The matching records.</returns>
        Task<IReadOnlyList<NfsStateMonitoredClient>> GetMonitoredClientsAsync(string? clientName, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NfsStateMonitoredClient>>(Array.Empty<NfsStateMonitoredClient>());
        }

        /// <summary>
        /// Forgets a monitored client, because it restarted or released everything. Unknown clients are ignored.
        /// </summary>
        /// <remarks>The default implementation does nothing.</remarks>
        /// <param name="client">The client (<see cref="NfsStateMonitoredClient.IsSameClient"/>).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the record is removed.</returns>
        Task RemoveMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Atomically turns the monitored clients of the named instances into pending notifications, all with one new NSM state
        /// number: odd, and different from every number the store handed out before
        /// (<see cref="NfsStateClientNotification.NextState"/>). The monitored records are removed, so a client that locks
        /// again through a new process under the same instance id gets a record of its own that sending does not remove. A
        /// notification already pending for the same client is replaced.
        /// </summary>
        /// <remarks>
        /// <see cref="NfsClusterGraceCoordinator"/> calls this after it began a grace period. The default implementation
        /// returns an empty list.
        /// </remarks>
        /// <param name="instanceIds">The instances that lost their state.</param>
        /// <param name="now">The current time.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The notifications this call made.</returns>
        Task<IReadOnlyList<NfsStateClientNotification>> CaptureMonitoredClientsAsync(IReadOnlyList<string> instanceIds, DateTimeOffset now, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NfsStateClientNotification>>(Array.Empty<NfsStateClientNotification>());
        }

        /// <summary>
        /// Returns every pending notification, including those another process captured and did not finish sending.
        /// </summary>
        /// <remarks>The default implementation returns an empty list.</remarks>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The pending notifications.</returns>
        Task<IReadOnlyList<NfsStateClientNotification>> GetClientNotificationsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NfsStateClientNotification>>(Array.Empty<NfsStateClientNotification>());
        }

        /// <summary>
        /// Removes a pending notification that was delivered or given up. A notification for the same client with another state
        /// number is newer and stays.
        /// </summary>
        /// <remarks>The default implementation does nothing.</remarks>
        /// <param name="notification">The notification.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the notification is removed.</returns>
        Task CompleteClientNotificationAsync(NfsStateClientNotification notification, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
