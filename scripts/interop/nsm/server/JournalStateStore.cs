namespace OpenNFS.Interop.Nsm
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.State;

    /// <summary>
    /// The state store of the lab: an in-memory store that writes what NLM and NSM change to a journal, and reads the journal
    /// back when another process opens it. One process at a time uses a journal.
    /// </summary>
    internal sealed class JournalStateStore : INfsStateStore
    {
        private readonly InMemoryNfsStateStore _Inner = new InMemoryNfsStateStore();
        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private readonly string _Path;

        private JournalStateStore(string path)
        {
            _Path = path;
        }

        internal int LockCount => _Inner.LockCount;

        internal static async Task<JournalStateStore> OpenAsync(string path)
        {
            JournalStateStore store = new JournalStateStore(path);
            if (File.Exists(path))
            {
                foreach (string line in await File.ReadAllLinesAsync(path).ConfigureAwait(false))
                {
                    await store.ReplayAsync(line.Split('\t')).ConfigureAwait(false);
                }
            }

            return store;
        }

        public async Task<NfsStateLockResult> TryAcquireLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            NfsStateLockResult result = await _Inner.TryAcquireLockAsync(lockRequest, scope, now, cancellationToken).ConfigureAwait(false);
            if (result.Granted)
            {
                await WriteAsync("lock", Encode(lockRequest)).ConfigureAwait(false);
            }

            return result;
        }

        public async Task ReleaseLockAsync(NfsStateLock lockRequest, CancellationToken cancellationToken)
        {
            await _Inner.ReleaseLockAsync(lockRequest, cancellationToken).ConfigureAwait(false);
            await WriteAsync("unlock", Encode(lockRequest)).ConfigureAwait(false);
        }

        public async Task RemoveClientAsync(string clientKey, CancellationToken cancellationToken)
        {
            await _Inner.RemoveClientAsync(clientKey, cancellationToken).ConfigureAwait(false);
            await WriteAsync("forget", clientKey).ConfigureAwait(false);
        }

        public async Task UpsertMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken)
        {
            await _Inner.UpsertMonitoredClientAsync(client, cancellationToken).ConfigureAwait(false);
            await WriteAsync("monitor", client.InstanceId, client.ClientName, client.ClientAddress, client.ServerAddress ?? string.Empty, client.ClientState.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            Console.WriteLine("LAB monitor " + client.ClientName + " at " + client.ClientAddress + " via " + client.ServerAddress + " state " + client.ClientState);
        }

        public Task<IReadOnlyList<NfsStateMonitoredClient>> GetMonitoredClientsAsync(string? clientName, CancellationToken cancellationToken) => _Inner.GetMonitoredClientsAsync(clientName, cancellationToken);

        public Task RemoveMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken) => _Inner.RemoveMonitoredClientAsync(client, cancellationToken);

        public Task<IReadOnlyList<NfsStateClientNotification>> CaptureMonitoredClientsAsync(IReadOnlyList<string> instanceIds, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.CaptureMonitoredClientsAsync(instanceIds, now, cancellationToken);

        public Task<IReadOnlyList<NfsStateClientNotification>> GetClientNotificationsAsync(CancellationToken cancellationToken) => _Inner.GetClientNotificationsAsync(cancellationToken);

        public Task CompleteClientNotificationAsync(NfsStateClientNotification notification, CancellationToken cancellationToken) => _Inner.CompleteClientNotificationAsync(notification, cancellationToken);

        public Task UpsertClientAsync(NfsStateClient client, CancellationToken cancellationToken) => _Inner.UpsertClientAsync(client, cancellationToken);

        public Task<IReadOnlyList<NfsStateClient>> FindClientsAsync(string identity, CancellationToken cancellationToken) => _Inner.FindClientsAsync(identity, cancellationToken);

        public Task<IReadOnlyList<NfsStateClient>> RemoveExpiredClientsAsync(DateTimeOffset now, CancellationToken cancellationToken) => _Inner.RemoveExpiredClientsAsync(now, cancellationToken);

        public Task<NfsStateOpenResult> TryAddOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.TryAddOpenAsync(open, scope, now, cancellationToken);

        public Task<NfsStateOpenResult> CheckOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.CheckOpenAsync(open, scope, now, cancellationToken);

        public Task UpdateOpenAsync(string openKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken) => _Inner.UpdateOpenAsync(openKey, shareAccess, shareDeny, cancellationToken);

        public Task RemoveOpenAsync(string openKey, CancellationToken cancellationToken) => _Inner.RemoveOpenAsync(openKey, cancellationToken);

        public Task<NfsStateLockResult> TestLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.TestLockAsync(lockRequest, scope, now, cancellationToken);

        public Task UpsertLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken) => _Inner.UpsertLockOwnerAsync(lockOwner, cancellationToken);

        public Task RemoveLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken) => _Inner.RemoveLockOwnerAsync(lockOwner, cancellationToken);

        public Task<bool> TryAddDelegationAsync(NfsStateDelegation delegation, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.TryAddDelegationAsync(delegation, now, cancellationToken);

        public Task RemoveDelegationAsync(string delegationKey, CancellationToken cancellationToken) => _Inner.RemoveDelegationAsync(delegationKey, cancellationToken);

        public Task<IReadOnlyList<NfsStateDelegation>> GetRecallRequestsAsync(string instanceId, CancellationToken cancellationToken) => _Inner.GetRecallRequestsAsync(instanceId, cancellationToken);

        public Task<NfsGracePeriod?> GetGracePeriodAsync(CancellationToken cancellationToken) => _Inner.GetGracePeriodAsync(cancellationToken);

        public Task<NfsGracePeriod> BeginGraceAsync(NfsGraceRequest request, CancellationToken cancellationToken) => _Inner.BeginGraceAsync(request, cancellationToken);

        public Task<bool> EndGraceAsync(long generation, CancellationToken cancellationToken) => _Inner.EndGraceAsync(generation, cancellationToken);

        public Task<bool> HasReclaimableOpenAsync(string identity, string ownerKey, string fileKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken) => _Inner.HasReclaimableOpenAsync(identity, ownerKey, fileKey, shareAccess, shareDeny, cancellationToken);

        public Task<bool> HasReclaimableLockAsync(string identity, string ownerKey, string fileKey, CancellationToken cancellationToken) => _Inner.HasReclaimableLockAsync(identity, ownerKey, fileKey, cancellationToken);

        public Task<bool> HasReclaimableConflictAsync(string fileKey, string? requesterIdentity, NfsStateIoKind kind, ulong offset, ulong length, DateTimeOffset now, CancellationToken cancellationToken) => _Inner.HasReclaimableConflictAsync(fileKey, requesterIdentity, kind, offset, length, now, cancellationToken);

        public Task<int> CompleteReclaimAsync(string identity, CancellationToken cancellationToken) => _Inner.CompleteReclaimAsync(identity, cancellationToken);

        private static string Encode(NfsStateLock value)
        {
            return string.Join(
                '\t',
                value.FileKey,
                value.ClientKey,
                value.InstanceId,
                value.Owner.CallerName,
                Convert.ToHexString(value.Owner.ToArray()),
                value.Owner.ProcessId.ToString(CultureInfo.InvariantCulture),
                value.Range.Offset.ToString(CultureInfo.InvariantCulture),
                value.Range.Length.ToString(CultureInfo.InvariantCulture),
                value.Exclusive ? "1" : "0");
        }

        private static NfsStateLock Decode(string[] fields)
        {
            return new NfsStateLock(
                fields[1],
                fields[2],
                fields[3],
                new NfsLockOwner(fields[4], Convert.FromHexString(fields[5]), int.Parse(fields[6], CultureInfo.InvariantCulture)),
                new NfsLockRange(ulong.Parse(fields[7], CultureInfo.InvariantCulture), ulong.Parse(fields[8], CultureInfo.InvariantCulture)),
                fields[9] == "1");
        }

        private async Task ReplayAsync(string[] fields)
        {
            switch (fields[0])
            {
                case "lock":
                    _ = await _Inner.TryAcquireLockAsync(Decode(fields), NfsStateConflictScope.AllInstances, DateTimeOffset.UtcNow, CancellationToken.None).ConfigureAwait(false);
                    break;
                case "unlock":
                    await _Inner.ReleaseLockAsync(Decode(fields), CancellationToken.None).ConfigureAwait(false);
                    break;
                case "forget":
                    await _Inner.RemoveClientAsync(fields[1], CancellationToken.None).ConfigureAwait(false);
                    break;
                case "monitor":
                    await _Inner.UpsertMonitoredClientAsync(
                        new NfsStateMonitoredClient(fields[1], fields[2], fields[3], fields[4].Length == 0 ? null : fields[4], int.Parse(fields[5], CultureInfo.InvariantCulture), DateTimeOffset.UtcNow),
                        CancellationToken.None).ConfigureAwait(false);
                    break;
            }
        }

        private async Task WriteAsync(params string[] fields)
        {
            await _Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await File.AppendAllTextAsync(_Path, string.Join('\t', fields) + "\n").ConfigureAwait(false);
            }
            finally
            {
                _Gate.Release();
            }
        }
    }
}
