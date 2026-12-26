namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.State;

    /// <summary>
    /// Test state store that forwards to an <see cref="InMemoryNfsStateStore"/> and injects faults: forged reclaim
    /// records, and a share conflict reported by the next <see cref="TryAddOpenAsync"/>. It does not implement
    /// <see cref="INfsStateStore.HasReclaimableConflictAsync"/>, so the interface's conservative default applies.
    /// </summary>
    internal sealed class FaultInjectingNfsStateStore : INfsStateStore
    {
        private readonly InMemoryNfsStateStore _Inner;
        private int _OpenConflictsToInject;

        internal FaultInjectingNfsStateStore(InMemoryNfsStateStore inner)
        {
            _Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <summary>
        /// When true, every reclaim-open check succeeds, as if the store had a record of the open.
        /// </summary>
        internal bool ForgeReclaimRecords { get; set; }

        /// <summary>
        /// Runs once after the next open check, before its answer reaches the server: what another instance does in between.
        /// </summary>
        internal Func<Task>? AfterNextOpenCheck { get; set; }

        /// <summary>
        /// Runs once after the next lock is granted, before the server learns of it.
        /// </summary>
        internal Func<Task>? AfterNextLockGrant { get; set; }

        /// <summary>
        /// Runs once before the next lock is released.
        /// </summary>
        internal Func<Task>? BeforeNextLockRelease { get; set; }

        /// <summary>
        /// Gets the last open recorded, as a host's own store sees it.
        /// </summary>
        internal NfsStateOpen? LastOpen { get; private set; }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, NfsStateOpen> _LastOpens = new System.Collections.Concurrent.ConcurrentDictionary<string, NfsStateOpen>(StringComparer.Ordinal);

        internal NfsStateOpen? LastOpenOf(string fileKey) => _LastOpens.GetValueOrDefault(fileKey);

        /// <summary>
        /// Gets the last lock granted, as a host's own store sees it.
        /// </summary>
        internal NfsStateLock? LastLock { get; private set; }

        internal int InjectedOpenConflicts { get; private set; }

        internal void InjectOpenConflicts(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "The count must not be negative.");
            }

            Interlocked.Exchange(ref _OpenConflictsToInject, count);
        }

        public Task UpsertClientAsync(NfsStateClient client, CancellationToken cancellationToken) => _Inner.UpsertClientAsync(client, cancellationToken);

        public Task<IReadOnlyList<NfsStateClient>> FindClientsAsync(string identity, CancellationToken cancellationToken) => _Inner.FindClientsAsync(identity, cancellationToken);

        public Task RemoveClientAsync(string clientKey, CancellationToken cancellationToken) => _Inner.RemoveClientAsync(clientKey, cancellationToken);

        public Task<IReadOnlyList<NfsStateClient>> RemoveExpiredClientsAsync(DateTimeOffset now, CancellationToken cancellationToken) => _Inner.RemoveExpiredClientsAsync(now, cancellationToken);

        public Task<NfsStateOpenResult> TryAddOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(open);
            int remaining = Volatile.Read(ref _OpenConflictsToInject);
            while (remaining > 0)
            {
                if (Interlocked.CompareExchange(ref _OpenConflictsToInject, remaining - 1, remaining) == remaining)
                {
                    InjectedOpenConflicts++;
                    return Task.FromResult(NfsStateOpenResult.ShareConflict(open));
                }

                remaining = Volatile.Read(ref _OpenConflictsToInject);
            }

            LastOpen = open;
            _LastOpens[open.FileKey] = open;
            return _Inner.TryAddOpenAsync(open, scope, now, cancellationToken);
        }

        public async Task<NfsStateOpenResult> CheckOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            NfsStateOpenResult result = await _Inner.CheckOpenAsync(open, scope, now, cancellationToken).ConfigureAwait(false);
            if (AfterNextOpenCheck is Func<Task> after)
            {
                AfterNextOpenCheck = null;
                await after().ConfigureAwait(false);
            }

            return result;
        }

        public Task UpdateOpenAsync(string openKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken) => _Inner.UpdateOpenAsync(openKey, shareAccess, shareDeny, cancellationToken);

        public Task RemoveOpenAsync(string openKey, CancellationToken cancellationToken) => _Inner.RemoveOpenAsync(openKey, cancellationToken);

        public async Task<NfsStateLockResult> TryAcquireLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            NfsStateLockResult result = await _Inner.TryAcquireLockAsync(lockRequest, scope, now, cancellationToken).ConfigureAwait(false);
            if (result.Granted)
            {
                LastLock = lockRequest;
                if (AfterNextLockGrant is Func<Task> after)
                {
                    AfterNextLockGrant = null;
                    await after().ConfigureAwait(false);
                }
            }

            return result;
        }

        public Task<NfsStateLockResult> TestLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.TestLockAsync(lockRequest, scope, now, cancellationToken);

        public async Task ReleaseLockAsync(NfsStateLock lockRequest, CancellationToken cancellationToken)
        {
            if (BeforeNextLockRelease is Func<Task> before)
            {
                BeforeNextLockRelease = null;
                await before().ConfigureAwait(false);
            }

            await _Inner.ReleaseLockAsync(lockRequest, cancellationToken).ConfigureAwait(false);
        }

        public Task UpsertLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken) => _Inner.UpsertLockOwnerAsync(lockOwner, cancellationToken);

        public Task RemoveLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken) => _Inner.RemoveLockOwnerAsync(lockOwner, cancellationToken);

        public Task<bool> TryAddDelegationAsync(NfsStateDelegation delegation, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.TryAddDelegationAsync(delegation, now, cancellationToken);

        public Task RemoveDelegationAsync(string delegationKey, CancellationToken cancellationToken) => _Inner.RemoveDelegationAsync(delegationKey, cancellationToken);

        public Task<IReadOnlyList<NfsStateDelegation>> GetRecallRequestsAsync(string instanceId, CancellationToken cancellationToken) => _Inner.GetRecallRequestsAsync(instanceId, cancellationToken);

        public Task<NfsGracePeriod?> GetGracePeriodAsync(CancellationToken cancellationToken) => _Inner.GetGracePeriodAsync(cancellationToken);

        public Task<NfsGracePeriod> BeginGraceAsync(NfsGraceRequest request, CancellationToken cancellationToken) => _Inner.BeginGraceAsync(request, cancellationToken);

        public Task<bool> EndGraceAsync(long generation, CancellationToken cancellationToken) => _Inner.EndGraceAsync(generation, cancellationToken);

        public async Task<bool> HasReclaimableOpenAsync(string identity, string ownerKey, string fileKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            bool recorded = await _Inner.HasReclaimableOpenAsync(identity, ownerKey, fileKey, shareAccess, shareDeny, cancellationToken).ConfigureAwait(false);
            return recorded || ForgeReclaimRecords;
        }

        public Task<bool> HasReclaimableLockAsync(string identity, string ownerKey, string fileKey, CancellationToken cancellationToken) => _Inner.HasReclaimableLockAsync(identity, ownerKey, fileKey, cancellationToken);

        public Task<int> CompleteReclaimAsync(string identity, CancellationToken cancellationToken) => _Inner.CompleteReclaimAsync(identity, cancellationToken);

        /// <summary>
        /// Gets or sets a value indicating whether recording a monitored client fails.
        /// </summary>
        public bool FailMonitoredClients { get; set; }

        public Task UpsertMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken) => FailMonitoredClients ? throw new System.IO.IOException("The injected store failure.") : _Inner.UpsertMonitoredClientAsync(client, cancellationToken);

        public Task<IReadOnlyList<NfsStateMonitoredClient>> GetMonitoredClientsAsync(string? clientName, CancellationToken cancellationToken) => _Inner.GetMonitoredClientsAsync(clientName, cancellationToken);

        public Task RemoveMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken) => _Inner.RemoveMonitoredClientAsync(client, cancellationToken);

        public Task<IReadOnlyList<NfsStateClientNotification>> CaptureMonitoredClientsAsync(IReadOnlyList<string> instanceIds, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.CaptureMonitoredClientsAsync(instanceIds, now, cancellationToken);

        public Task<IReadOnlyList<NfsStateClientNotification>> GetClientNotificationsAsync(CancellationToken cancellationToken) => _Inner.GetClientNotificationsAsync(cancellationToken);

        public Task CompleteClientNotificationAsync(NfsStateClientNotification notification, CancellationToken cancellationToken) => _Inner.CompleteClientNotificationAsync(notification, cancellationToken);
    }
}
