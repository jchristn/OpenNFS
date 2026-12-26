namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Delegations;

    /// <summary>
    /// In-process <see cref="INfsStateStore"/>. Each server uses its own instance by default, which keeps
    /// single-instance behavior identical to a server without a store. Several servers in one process can share one
    /// instance to form a cluster (useful for tests and for hosts that run every instance in one process).
    /// </summary>
    /// <remarks>
    /// All members are thread safe; every operation runs under one lock, so conflict checks and inserts are atomic.
    /// State is lost when the process exits.
    /// </remarks>
    public sealed class InMemoryNfsStateStore : INfsStateStore
    {
        private const uint ShareDenyRead = 1U;
        private const uint ShareDenyWrite = 2U;
        private const int MaximumRememberedMoves = 4096;

        private readonly object _SyncRoot = new object();
        private readonly Dictionary<string, NfsStateClient> _Clients = new Dictionary<string, NfsStateClient>(StringComparer.Ordinal);
        private readonly Dictionary<string, NfsStateOpen> _Opens = new Dictionary<string, NfsStateOpen>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<NfsStateLock>> _LocksByFile = new Dictionary<string, List<NfsStateLock>>(NfsStateFileKeys.Comparer);
        private readonly Dictionary<string, NfsStateLockOwner> _LockOwners = new Dictionary<string, NfsStateLockOwner>(StringComparer.Ordinal);
        private readonly Dictionary<string, NfsStateDelegation> _Delegations = new Dictionary<string, NfsStateDelegation>(StringComparer.Ordinal);
        private readonly HashSet<string> _RecallRequested = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<NfsStateReclaimOpen> _ReclaimOpens = new List<NfsStateReclaimOpen>();
        private readonly HashSet<string> _ReclaimLocks = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<NfsStateReclaimLock> _ReclaimLockRanges = new List<NfsStateReclaimLock>();
        private readonly List<NfsStateSourcePathMove> _Moves = new List<NfsStateSourcePathMove>();
        private readonly Dictionary<string, NfsStateMonitoredClient> _MonitoredClients = new Dictionary<string, NfsStateMonitoredClient>(StringComparer.Ordinal);
        private readonly Dictionary<string, NfsStateClientNotification> _ClientNotifications = new Dictionary<string, NfsStateClientNotification>(StringComparer.Ordinal);
        // A new process starts from the clock, so its numbers differ from the ones an earlier process sent.
        private int _StatusMonitorState = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() & 0x3FFFFFFFL) * 2;
        private long _MoveSequence;
        private NfsGracePeriod? _Grace;
        private readonly int _MaximumLockRangesPerOwner;
        private long _Generation;

        /// <summary>
        /// Initializes a new instance of the <see cref="InMemoryNfsStateStore"/> class with no state and the default
        /// bound on byte ranges per lock-owner and file, <see cref="NfsStateLimits.DefaultMaximumLockRangesPerOwner"/>.
        /// </summary>
        public InMemoryNfsStateStore()
            : this(NfsStateLimits.DefaultMaximumLockRangesPerOwner)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="InMemoryNfsStateStore"/> class with no state.
        /// </summary>
        /// <param name="maximumLockRangesPerOwner">
        /// The largest number of distinct byte ranges one lock-owner may hold on one file, counted after adjacent and
        /// overlapping ranges of the same type are merged; <see cref="TryAcquireLockAsync"/> returns
        /// <see cref="NfsStateLockResult.LimitExceededResult"/> for a lock that would pass it.
        /// Minimum value: 1. Maximum value: <see cref="NfsStateLimits.MaximumCountLimit"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumLockRangesPerOwner"/> is out of range.</exception>
        public InMemoryNfsStateStore(int maximumLockRangesPerOwner)
        {
            if (maximumLockRangesPerOwner < 1 || maximumLockRangesPerOwner > NfsStateLimits.MaximumCountLimit)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumLockRangesPerOwner),
                    maximumLockRangesPerOwner,
                    "The maximum lock ranges per owner must be between 1 and " + NfsStateLimits.MaximumCountLimit + ".");
            }

            _MaximumLockRangesPerOwner = maximumLockRangesPerOwner;
        }

        /// <summary>
        /// Gets the largest number of distinct byte ranges one lock-owner may hold on one file.
        /// </summary>
        public int MaximumLockRangesPerOwner => _MaximumLockRangesPerOwner;

        /// <summary>
        /// Gets the number of recorded client registrations.
        /// </summary>
        public int ClientCount
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _Clients.Count;
                }
            }
        }

        /// <summary>
        /// Gets the number of recorded opens.
        /// </summary>
        public int OpenCount
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _Opens.Count;
                }
            }
        }

        /// <summary>
        /// Gets the number of recorded byte-range lock segments.
        /// </summary>
        public int LockCount
        {
            get
            {
                lock (_SyncRoot)
                {
                    int count = 0;
                    foreach (List<NfsStateLock> locks in _LocksByFile.Values)
                    {
                        count += locks.Count;
                    }

                    return count;
                }
            }
        }

        /// <inheritdoc />
        public Task UpsertClientAsync(NfsStateClient client, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _Clients[client.ClientKey] = client;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateClient>> FindClientsAsync(string identity, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(identity, nameof(identity));
            cancellationToken.ThrowIfCancellationRequested();
            List<NfsStateClient> matches = new List<NfsStateClient>();
            lock (_SyncRoot)
            {
                foreach (NfsStateClient client in _Clients.Values)
                {
                    if (string.Equals(client.Identity, identity, StringComparison.Ordinal))
                    {
                        matches.Add(client);
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateClient>>(matches);
        }

        /// <inheritdoc />
        public Task RemoveClientAsync(string clientKey, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                RemoveClientStateUnlocked(clientKey);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateClient>> RemoveExpiredClientsAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<NfsStateClient> removed = new List<NfsStateClient>();
            lock (_SyncRoot)
            {
                foreach (NfsStateClient client in _Clients.Values)
                {
                    if (client.IsExpired(now))
                    {
                        removed.Add(client);
                    }
                }

                for (int index = 0; index < removed.Count; index++)
                {
                    RemoveClientStateUnlocked(removed[index].ClientKey);
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateClient>>(removed);
        }

        /// <inheritdoc />
        public Task<NfsStateOpenResult> TryAddOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(open);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NfsStateOpenResult result = CheckOpenUnlocked(open, scope, now, markRecall: true);
                if (result.Succeeded)
                {
                    _Opens[open.OpenKey] = open;
                }

                return Task.FromResult(result);
            }
        }

        /// <inheritdoc />
        public Task<NfsStateOpenResult> CheckOpenAsync(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(open);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                return Task.FromResult(CheckOpenUnlocked(open, scope, now, markRecall: false));
            }
        }

        /// <inheritdoc />
        public Task UpdateOpenAsync(string openKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(openKey, nameof(openKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                if (_Opens.TryGetValue(openKey, out NfsStateOpen? existing))
                {
                    _Opens[openKey] = existing.WithShare(shareAccess, shareDeny);
                }
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task RemoveOpenAsync(string openKey, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(openKey, nameof(openKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _Opens.Remove(openKey);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<NfsStateLockResult> TryAcquireLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(lockRequest);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NfsStateLock? conflict = FindLockConflictUnlocked(lockRequest, scope, now);
                if (conflict is not null)
                {
                    return Task.FromResult(NfsStateLockResult.Denied(conflict));
                }

                // Work on the owner's own ranges first so the bound is checked before the table grows.
                _LocksByFile.TryGetValue(lockRequest.FileKey, out List<NfsStateLock>? existing);
                List<NfsStateLock> ownerRanges = new List<NfsStateLock>();
                if (existing is not null)
                {
                    for (int index = 0; index < existing.Count; index++)
                    {
                        if (existing[index].IsSameOwner(lockRequest))
                        {
                            ownerRanges.Add(existing[index]);
                        }
                    }
                }

                SubtractOwnerRangeUnlocked(ownerRanges, lockRequest);
                MergeOwnerRangeUnlocked(ownerRanges, lockRequest);
                if (ownerRanges.Count > _MaximumLockRangesPerOwner)
                {
                    return Task.FromResult(NfsStateLockResult.LimitExceededResult);
                }

                List<NfsStateLock> locks = GetOrCreateLocksUnlocked(lockRequest.FileKey);
                locks.RemoveAll(held => held.IsSameOwner(lockRequest));
                locks.AddRange(ownerRanges);
                return Task.FromResult(NfsStateLockResult.GrantedResult);
            }
        }

        /// <inheritdoc />
        public Task<NfsStateLockResult> TestLockAsync(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(lockRequest);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NfsStateLock? conflict = FindLockConflictUnlocked(lockRequest, scope, now);
                return Task.FromResult(conflict is null ? NfsStateLockResult.GrantedResult : NfsStateLockResult.Denied(conflict));
            }
        }

        /// <inheritdoc />
        public Task ReleaseLockAsync(NfsStateLock lockRequest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(lockRequest);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                if (_LocksByFile.TryGetValue(lockRequest.FileKey, out List<NfsStateLock>? locks))
                {
                    SubtractOwnerRangeUnlocked(locks, lockRequest);
                    if (locks.Count == 0)
                    {
                        _LocksByFile.Remove(lockRequest.FileKey);
                    }
                }
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task UpsertLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(lockOwner);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _LockOwners[CreateLockOwnerKey(lockOwner.ClientKey, lockOwner.OwnerKey, lockOwner.FileKey)] = lockOwner;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task RemoveLockOwnerAsync(NfsStateLockOwner lockOwner, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(lockOwner);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _LockOwners.Remove(CreateLockOwnerKey(lockOwner.ClientKey, lockOwner.OwnerKey, lockOwner.FileKey));
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<bool> HasStateForSourcePathAsync(string sourcePath, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(sourcePath, nameof(sourcePath));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                foreach (NfsStateOpen open in _Opens.Values)
                {
                    if (NfsStateSourcePaths.PathKeyNames(open.FileKey, sourcePath))
                    {
                        return Task.FromResult(true);
                    }
                }

                foreach (KeyValuePair<string, List<NfsStateLock>> entry in _LocksByFile)
                {
                    if (entry.Value.Count > 0 && NfsStateSourcePaths.PathKeyNames(entry.Key, sourcePath))
                    {
                        return Task.FromResult(true);
                    }
                }

                return Task.FromResult(false);
            }
        }

        /// <inheritdoc />
        public Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, string instanceId, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(fromSourcePath, nameof(fromSourcePath));
            NfsStateGuard.RequireText(toSourcePath, nameof(toSourcePath));
            NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _MoveSequence++;
                _Moves.Add(new NfsStateSourcePathMove(_MoveSequence, fromSourcePath, toSourcePath, instanceId));
                if (_Moves.Count > MaximumRememberedMoves)
                {
                    _Moves.RemoveRange(0, _Moves.Count - MaximumRememberedMoves);
                }

                foreach (NfsStateOpen open in new List<NfsStateOpen>(_Opens.Values))
                {
                    string? moved = NfsStateSourcePaths.RebasePathKey(open.FileKey, fromSourcePath, toSourcePath);
                    if (moved is not null)
                    {
                        _Opens[open.OpenKey] = new NfsStateOpen(open.OpenKey, moved, open.ClientKey, open.OwnerKey, open.InstanceId, open.ShareAccess, open.ShareDeny);
                    }
                }

                foreach (KeyValuePair<string, List<NfsStateLock>> entry in new List<KeyValuePair<string, List<NfsStateLock>>>(_LocksByFile))
                {
                    string? moved = NfsStateSourcePaths.RebasePathKey(entry.Key, fromSourcePath, toSourcePath);
                    if (moved is null)
                    {
                        continue;
                    }

                    _LocksByFile.Remove(entry.Key);
                    List<NfsStateLock> target = GetOrCreateLocksUnlocked(moved);
                    for (int index = 0; index < entry.Value.Count; index++)
                    {
                        NfsStateLock lockRecord = entry.Value[index];
                        target.Add(new NfsStateLock(moved, lockRecord.ClientKey, lockRecord.InstanceId, lockRecord.Owner, lockRecord.Range, lockRecord.Exclusive));
                    }
                }

                foreach (KeyValuePair<string, NfsStateLockOwner> entry in new List<KeyValuePair<string, NfsStateLockOwner>>(_LockOwners))
                {
                    string? moved = NfsStateSourcePaths.RebasePathKey(entry.Value.FileKey, fromSourcePath, toSourcePath);
                    if (moved is null)
                    {
                        continue;
                    }

                    NfsStateLockOwner owner = entry.Value;
                    _LockOwners.Remove(entry.Key);
                    _LockOwners[CreateLockOwnerKey(owner.ClientKey, owner.OwnerKey, moved)] = new NfsStateLockOwner(owner.ClientKey, owner.OwnerKey, moved, owner.InstanceId);
                }

                foreach (NfsStateDelegation delegation in new List<NfsStateDelegation>(_Delegations.Values))
                {
                    string? moved = NfsStateSourcePaths.RebasePathKey(delegation.FileKey, fromSourcePath, toSourcePath);
                    if (moved is not null)
                    {
                        _Delegations[delegation.DelegationKey] = new NfsStateDelegation(delegation.DelegationKey, moved, delegation.ClientKey, delegation.InstanceId, delegation.Kind);
                    }
                }
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateSourcePathMove>> GetSourcePathMovesAsync(long afterSequence, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                List<NfsStateSourcePathMove> moves = new List<NfsStateSourcePathMove>();
                for (int index = 0; index < _Moves.Count; index++)
                {
                    if (_Moves[index].Sequence > afterSequence)
                    {
                        moves.Add(_Moves[index]);
                    }
                }

                return Task.FromResult<IReadOnlyList<NfsStateSourcePathMove>>(moves);
            }
        }

        /// <inheritdoc />
        public Task<bool> TryAddDelegationAsync(NfsStateDelegation delegation, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(delegation);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                if (DelegationConflictsUnlocked(delegation, now))
                {
                    return Task.FromResult(false);
                }

                _Delegations[delegation.DelegationKey] = delegation;
                _RecallRequested.Remove(delegation.DelegationKey);
                return Task.FromResult(true);
            }
        }

        /// <inheritdoc />
        public Task RemoveDelegationAsync(string delegationKey, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(delegationKey, nameof(delegationKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _Delegations.Remove(delegationKey);
                _RecallRequested.Remove(delegationKey);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateDelegation>> GetRecallRequestsAsync(string instanceId, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            cancellationToken.ThrowIfCancellationRequested();
            List<NfsStateDelegation> requests = new List<NfsStateDelegation>();
            lock (_SyncRoot)
            {
                foreach (string key in _RecallRequested)
                {
                    if (_Delegations.TryGetValue(key, out NfsStateDelegation? delegation)
                        && string.Equals(delegation.InstanceId, instanceId, StringComparison.Ordinal))
                    {
                        requests.Add(delegation);
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateDelegation>>(requests);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateDelegation>> RequestDelegationRecallAsync(string fileKey, string instanceId, NfsStateIoKind kind, DateTimeOffset now, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            cancellationToken.ThrowIfCancellationRequested();
            List<NfsStateDelegation> conflicting = new List<NfsStateDelegation>();
            lock (_SyncRoot)
            {
                foreach (NfsStateDelegation delegation in _Delegations.Values)
                {
                    if (string.Equals(delegation.InstanceId, instanceId, StringComparison.Ordinal)
                        || !NfsStateFileKeys.AreSame(delegation.FileKey, fileKey)
                        || !IsLiveUnlocked(delegation.ClientKey, now)
                        || (kind == NfsStateIoKind.Read && delegation.Kind != NfsDelegationKind.Write))
                    {
                        continue;
                    }

                    _RecallRequested.Add(delegation.DelegationKey);
                    conflicting.Add(delegation);
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateDelegation>>(conflicting);
        }

        /// <inheritdoc />
        public Task<NfsGracePeriod?> GetGracePeriodAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                return Task.FromResult(_Grace);
            }
        }

        /// <inheritdoc />
        public Task<NfsGracePeriod> BeginGraceAsync(NfsGraceRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                DateTimeOffset startsUtc = request.StartsUtc;
                DateTimeOffset endsUtc = request.EndsUtc;
                List<string> instanceIds = new List<string>();
                if (_Grace is not null && _Grace.IsActive(request.StartsUtc))
                {
                    startsUtc = _Grace.StartsUtc < startsUtc ? _Grace.StartsUtc : startsUtc;
                    endsUtc = _Grace.EndsUtc > endsUtc ? _Grace.EndsUtc : endsUtc;
                    instanceIds.AddRange(_Grace.InstanceIds);
                }
                else
                {
                    _ReclaimOpens.Clear();
                    _ReclaimLocks.Clear();
                    _ReclaimLockRanges.Clear();
                }

                HashSet<string> captured = new HashSet<string>(request.InstanceIds, StringComparer.Ordinal);
                CaptureInstancesUnlocked(captured, request.StartsUtc);
                foreach (string instanceId in captured)
                {
                    if (!instanceIds.Contains(instanceId))
                    {
                        instanceIds.Add(instanceId);
                    }
                }

                _Generation++;
                _Grace = new NfsGracePeriod(_Generation, startsUtc, endsUtc, request.Reason, instanceIds);
                return Task.FromResult(_Grace);
            }
        }

        /// <inheritdoc />
        public Task<bool> EndGraceAsync(long generation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                if (_Grace is null || _Grace.Generation != generation)
                {
                    return Task.FromResult(false);
                }

                _Grace = null;
                _ReclaimOpens.Clear();
                _ReclaimLocks.Clear();
                _ReclaimLockRanges.Clear();
                return Task.FromResult(true);
            }
        }

        /// <inheritdoc />
        public Task<bool> HasReclaimableOpenAsync(string identity, string ownerKey, string fileKey, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(identity, nameof(identity));
            NfsStateGuard.RequireText(ownerKey, nameof(ownerKey));
            NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                for (int index = 0; index < _ReclaimOpens.Count; index++)
                {
                    NfsStateReclaimOpen candidate = _ReclaimOpens[index];
                    if (string.Equals(candidate.Identity, identity, StringComparison.Ordinal)
                        && string.Equals(candidate.OwnerKey, ownerKey, StringComparison.Ordinal)
                        && NfsStateFileKeys.AreSame(candidate.FileKey, fileKey)
                        && candidate.ShareAccess == shareAccess
                        && candidate.ShareDeny == shareDeny)
                    {
                        return Task.FromResult(true);
                    }
                }

                return Task.FromResult(false);
            }
        }

        /// <inheritdoc />
        public Task<bool> HasReclaimableLockAsync(string identity, string ownerKey, string fileKey, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(identity, nameof(identity));
            NfsStateGuard.RequireText(ownerKey, nameof(ownerKey));
            NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                return Task.FromResult(_ReclaimLocks.Contains(CreateReclaimLockKey(identity, ownerKey, fileKey)));
            }
        }

        /// <inheritdoc />
        public Task<bool> HasReclaimableConflictAsync(
            string fileKey,
            string? requesterIdentity,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            cancellationToken.ThrowIfCancellationRequested();
            ulong lastByte = length == 0UL || offset > ulong.MaxValue - (length - 1UL)
                ? ulong.MaxValue
                : offset + length - 1UL;
            uint deniedBit = kind == NfsStateIoKind.Read ? ShareDenyRead : ShareDenyWrite;
            lock (_SyncRoot)
            {
                if (_Grace is null || !_Grace.IsActive(now))
                {
                    return Task.FromResult(false);
                }

                for (int index = 0; index < _ReclaimOpens.Count; index++)
                {
                    NfsStateReclaimOpen open = _ReclaimOpens[index];
                    if ((open.ShareDeny & deniedBit) != 0U
                        && !string.Equals(open.Identity, requesterIdentity, StringComparison.Ordinal)
                        && NfsStateFileKeys.AreSame(open.FileKey, fileKey))
                    {
                        return Task.FromResult(true);
                    }
                }

                for (int index = 0; index < _ReclaimLockRanges.Count; index++)
                {
                    NfsStateReclaimLock held = _ReclaimLockRanges[index];
                    if ((held.Exclusive || kind == NfsStateIoKind.Write)
                        && held.FirstByte <= lastByte
                        && offset <= held.LastByte
                        && !string.Equals(held.Identity, requesterIdentity, StringComparison.Ordinal)
                        && NfsStateFileKeys.AreSame(held.FileKey, fileKey))
                    {
                        return Task.FromResult(true);
                    }
                }

                return Task.FromResult(false);
            }
        }

        /// <inheritdoc />
        public Task<int> CompleteReclaimAsync(string identity, CancellationToken cancellationToken)
        {
            NfsStateGuard.RequireText(identity, nameof(identity));
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _ReclaimOpens.RemoveAll(candidate => string.Equals(candidate.Identity, identity, StringComparison.Ordinal));
                string prefix = identity + "\n";
                _ReclaimLocks.RemoveWhere(candidate => candidate.StartsWith(prefix, StringComparison.Ordinal));
                _ReclaimLockRanges.RemoveAll(candidate => string.Equals(candidate.Identity, identity, StringComparison.Ordinal));

                HashSet<string> remaining = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < _ReclaimOpens.Count; index++)
                {
                    remaining.Add(_ReclaimOpens[index].Identity);
                }

                foreach (string key in _ReclaimLocks)
                {
                    remaining.Add(key.Substring(0, key.IndexOf('\n', StringComparison.Ordinal)));
                }

                // NLM has no RECLAIM_COMPLETE. While an NLM client may still reclaim, its records keep the grace period from
                // ending early.
                for (int index = 0; index < _ReclaimLockRanges.Count; index++)
                {
                    if (_ReclaimLockRanges[index].Identity.StartsWith(NfsStateClientIdentities.NlmPrefix, StringComparison.Ordinal))
                    {
                        remaining.Add(_ReclaimLockRanges[index].Identity);
                    }
                }

                return Task.FromResult(remaining.Count);
            }
        }

        /// <inheritdoc />
        public Task UpsertMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _MonitoredClients[client.Key] = client;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateMonitoredClient>> GetMonitoredClientsAsync(string? clientName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<NfsStateMonitoredClient> matches = new List<NfsStateMonitoredClient>();
            lock (_SyncRoot)
            {
                foreach (NfsStateMonitoredClient client in _MonitoredClients.Values)
                {
                    if (clientName is null || string.Equals(client.ClientName, clientName, StringComparison.Ordinal))
                    {
                        matches.Add(client);
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateMonitoredClient>>(matches);
        }

        /// <inheritdoc />
        public Task RemoveMonitoredClientAsync(NfsStateMonitoredClient client, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                _MonitoredClients.Remove(client.Key);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateClientNotification>> CaptureMonitoredClientsAsync(IReadOnlyList<string> instanceIds, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(instanceIds);
            cancellationToken.ThrowIfCancellationRequested();
            HashSet<string> captured = new HashSet<string>(instanceIds, StringComparer.Ordinal);
            List<NfsStateClientNotification> notifications = new List<NfsStateClientNotification>();
            lock (_SyncRoot)
            {
                List<NfsStateMonitoredClient> clients = new List<NfsStateMonitoredClient>();
                foreach (NfsStateMonitoredClient client in _MonitoredClients.Values)
                {
                    if (captured.Contains(client.InstanceId))
                    {
                        clients.Add(client);
                    }
                }

                if (clients.Count > 0)
                {
                    _StatusMonitorState = NfsStateClientNotification.NextState(_StatusMonitorState);
                }

                for (int index = 0; index < clients.Count; index++)
                {
                    NfsStateClientNotification notification = new NfsStateClientNotification(clients[index], _StatusMonitorState, now);
                    _MonitoredClients.Remove(clients[index].Key);
                    _ClientNotifications[clients[index].Key] = notification;
                    notifications.Add(notification);
                }
            }

            return Task.FromResult<IReadOnlyList<NfsStateClientNotification>>(notifications);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<NfsStateClientNotification>> GetClientNotificationsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                return Task.FromResult<IReadOnlyList<NfsStateClientNotification>>(new List<NfsStateClientNotification>(_ClientNotifications.Values));
            }
        }

        /// <inheritdoc />
        public Task CompleteClientNotificationAsync(NfsStateClientNotification notification, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(notification);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                if (_ClientNotifications.TryGetValue(notification.Client.Key, out NfsStateClientNotification? pending)
                    && pending.State == notification.State)
                {
                    _ClientNotifications.Remove(notification.Client.Key);
                }
            }

            return Task.CompletedTask;
        }

        private static string CreateLockOwnerKey(string clientKey, string ownerKey, string fileKey)
        {
            return clientKey + "\n" + ownerKey + "\n" + fileKey.ToUpperInvariant();
        }

        private static string CreateReclaimLockKey(string identity, string ownerKey, string fileKey)
        {
            return identity + "\n" + ownerKey + "\n" + fileKey.ToUpperInvariant();
        }

        private static bool InScope(string candidateInstanceId, string requestInstanceId, NfsStateConflictScope scope)
        {
            return scope == NfsStateConflictScope.AllInstances
                || !string.Equals(candidateInstanceId, requestInstanceId, StringComparison.Ordinal);
        }

        private bool IsLiveUnlocked(string clientKey, DateTimeOffset now)
        {
            return !_Clients.TryGetValue(clientKey, out NfsStateClient? client) || !client.IsExpired(now);
        }

        private NfsStateOpenResult CheckOpenUnlocked(NfsStateOpen open, NfsStateConflictScope scope, DateTimeOffset now, bool markRecall)
        {
            foreach (NfsStateDelegation delegation in _Delegations.Values)
            {
                if (string.Equals(delegation.ClientKey, open.ClientKey, StringComparison.Ordinal)
                    || !NfsStateFileKeys.AreSame(delegation.FileKey, open.FileKey)
                    || !InScope(delegation.InstanceId, open.InstanceId, scope)
                    || !IsLiveUnlocked(delegation.ClientKey, now)
                    || !delegation.ConflictsWithOpen(open.ShareAccess, open.ShareDeny))
                {
                    continue;
                }

                if (markRecall)
                {
                    _RecallRequested.Add(delegation.DelegationKey);
                }

                return NfsStateOpenResult.DelegationConflict(delegation);
            }

            foreach (NfsStateOpen existing in _Opens.Values)
            {
                if ((string.Equals(existing.ClientKey, open.ClientKey, StringComparison.Ordinal)
                        && string.Equals(existing.OwnerKey, open.OwnerKey, StringComparison.Ordinal))
                    || !NfsStateFileKeys.AreSame(existing.FileKey, open.FileKey)
                    || !InScope(existing.InstanceId, open.InstanceId, scope)
                    || !IsLiveUnlocked(existing.ClientKey, now))
                {
                    continue;
                }

                if (existing.ConflictsWith(open.ShareAccess, open.ShareDeny))
                {
                    return NfsStateOpenResult.ShareConflict(existing);
                }
            }

            return NfsStateOpenResult.Allowed;
        }

        private NfsStateLock? FindLockConflictUnlocked(NfsStateLock lockRequest, NfsStateConflictScope scope, DateTimeOffset now)
        {
            if (!_LocksByFile.TryGetValue(lockRequest.FileKey, out List<NfsStateLock>? locks))
            {
                return null;
            }

            for (int index = 0; index < locks.Count; index++)
            {
                NfsStateLock held = locks[index];
                if (InScope(held.InstanceId, lockRequest.InstanceId, scope)
                    && IsLiveUnlocked(held.ClientKey, now)
                    && held.ConflictsWith(lockRequest))
                {
                    return held;
                }
            }

            return null;
        }

        private List<NfsStateLock> GetOrCreateLocksUnlocked(string fileKey)
        {
            if (!_LocksByFile.TryGetValue(fileKey, out List<NfsStateLock>? locks))
            {
                locks = new List<NfsStateLock>();
                _LocksByFile.Add(fileKey, locks);
            }

            return locks;
        }

        private static void SubtractOwnerRangeUnlocked(List<NfsStateLock> locks, NfsStateLock range)
        {
            for (int index = locks.Count - 1; index >= 0; index--)
            {
                NfsStateLock held = locks[index];
                if (!held.IsSameOwner(range) || !held.Overlaps(range))
                {
                    continue;
                }

                locks.RemoveAt(index);
                if (held.FirstByte < range.FirstByte)
                {
                    locks.Add(held.WithSpan(held.FirstByte, range.FirstByte - 1UL));
                }

                if (held.LastByte > range.LastByte)
                {
                    locks.Add(held.WithSpan(range.LastByte + 1UL, held.LastByte));
                }
            }
        }

        private static void MergeOwnerRangeUnlocked(List<NfsStateLock> ownerRanges, NfsStateLock range)
        {
            // The owner's ranges no longer overlap the request (SubtractOwnerRangeUnlocked ran first); absorb the ranges of
            // the same type that touch it, so a run of adjacent locks counts as one range.
            ulong first = range.FirstByte;
            ulong last = range.LastByte;
            bool merged = false;
            for (int index = ownerRanges.Count - 1; index >= 0; index--)
            {
                NfsStateLock held = ownerRanges[index];
                if (held.Exclusive != range.Exclusive)
                {
                    continue;
                }

                bool touchesBelow = held.LastByte != ulong.MaxValue && held.LastByte + 1UL == first;
                bool touchesAbove = last != ulong.MaxValue && last + 1UL == held.FirstByte;
                if (!touchesBelow && !touchesAbove)
                {
                    continue;
                }

                first = Math.Min(first, held.FirstByte);
                last = Math.Max(last, held.LastByte);
                ownerRanges.RemoveAt(index);
                merged = true;
            }

            ownerRanges.Add(merged ? range.WithSpan(first, last) : range);
        }

        private bool DelegationConflictsUnlocked(NfsStateDelegation delegation, DateTimeOffset now)
        {
            bool writeDelegation = delegation.Kind == NfsDelegationKind.Write;
            foreach (NfsStateOpen open in _Opens.Values)
            {
                if (!IsForeign(open.InstanceId, open.ClientKey, open.FileKey, delegation, now))
                {
                    continue;
                }

                if (writeDelegation || (open.ShareAccess & 2U) != 0U || (open.ShareDeny & 1U) != 0U)
                {
                    return true;
                }
            }

            if (_LocksByFile.TryGetValue(delegation.FileKey, out List<NfsStateLock>? locks))
            {
                for (int index = 0; index < locks.Count; index++)
                {
                    NfsStateLock held = locks[index];
                    if (IsForeign(held.InstanceId, held.ClientKey, held.FileKey, delegation, now)
                        && (writeDelegation || held.Exclusive))
                    {
                        return true;
                    }
                }
            }

            foreach (NfsStateDelegation existing in _Delegations.Values)
            {
                if (IsForeign(existing.InstanceId, existing.ClientKey, existing.FileKey, delegation, now)
                    && (writeDelegation || existing.Kind == NfsDelegationKind.Write))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsForeign(string instanceId, string clientKey, string fileKey, NfsStateDelegation delegation, DateTimeOffset now)
        {
            return !string.Equals(instanceId, delegation.InstanceId, StringComparison.Ordinal)
                && !string.Equals(clientKey, delegation.ClientKey, StringComparison.Ordinal)
                && NfsStateFileKeys.AreSame(fileKey, delegation.FileKey)
                && IsLiveUnlocked(clientKey, now);
        }

        private void CaptureInstancesUnlocked(HashSet<string> instanceIds, DateTimeOffset now)
        {
            if (instanceIds.Count == 0)
            {
                return;
            }

            Dictionary<string, string> identityByClient = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> capturedClients = new List<string>();
            foreach (NfsStateClient client in _Clients.Values)
            {
                if (!instanceIds.Contains(client.InstanceId))
                {
                    continue;
                }

                capturedClients.Add(client.ClientKey);
                if (!client.IsExpired(now))
                {
                    identityByClient[client.ClientKey] = client.Identity;
                }
            }

            foreach (NfsStateOpen open in _Opens.Values)
            {
                if (instanceIds.Contains(open.InstanceId)
                    && identityByClient.TryGetValue(open.ClientKey, out string? identity))
                {
                    _ReclaimOpens.Add(new NfsStateReclaimOpen(identity, open.OwnerKey, open.FileKey, open.ShareAccess, open.ShareDeny));
                }
            }

            foreach (NfsStateLockOwner lockOwner in _LockOwners.Values)
            {
                if (instanceIds.Contains(lockOwner.InstanceId)
                    && identityByClient.TryGetValue(lockOwner.ClientKey, out string? identity))
                {
                    _ReclaimLocks.Add(CreateReclaimLockKey(identity, lockOwner.OwnerKey, lockOwner.FileKey));
                }
            }

            HashSet<string> capturedClientKeys = new HashSet<string>(capturedClients, StringComparer.Ordinal);
            foreach (List<NfsStateLock> locks in _LocksByFile.Values)
            {
                for (int index = 0; index < locks.Count; index++)
                {
                    NfsStateLock held = locks[index];
                    if (!instanceIds.Contains(held.InstanceId))
                    {
                        continue;
                    }

                    string? lockIdentity;
                    if (identityByClient.TryGetValue(held.ClientKey, out string? clientIdentity))
                    {
                        lockIdentity = clientIdentity;
                    }
                    else if (capturedClientKeys.Contains(held.ClientKey))
                    {
                        lockIdentity = null;
                    }
                    else
                    {
                        lockIdentity = NfsStateClientIdentities.CreateNlm(held.Owner.CallerName);
                    }

                    if (lockIdentity is not null)
                    {
                        _ReclaimLockRanges.Add(new NfsStateReclaimLock(lockIdentity, held.FileKey, held.FirstByte, held.LastByte, held.Exclusive));
                    }
                }
            }

            for (int index = 0; index < capturedClients.Count; index++)
            {
                _Clients.Remove(capturedClients[index]);
            }

            RemoveWhereUnlocked(_Opens, open => instanceIds.Contains(open.InstanceId));
            RemoveWhereUnlocked(_LockOwners, owner => instanceIds.Contains(owner.InstanceId));
            RemoveWhereUnlocked(_Delegations, delegation => instanceIds.Contains(delegation.InstanceId));
            RemoveLocksWhereUnlocked(held => instanceIds.Contains(held.InstanceId));
            _RecallRequested.RemoveWhere(key => !_Delegations.ContainsKey(key));
        }

        private void RemoveClientStateUnlocked(string clientKey)
        {
            _Clients.Remove(clientKey);
            RemoveWhereUnlocked(_Opens, open => string.Equals(open.ClientKey, clientKey, StringComparison.Ordinal));
            RemoveWhereUnlocked(_LockOwners, owner => string.Equals(owner.ClientKey, clientKey, StringComparison.Ordinal));
            RemoveWhereUnlocked(_Delegations, delegation => string.Equals(delegation.ClientKey, clientKey, StringComparison.Ordinal));
            RemoveLocksWhereUnlocked(held => string.Equals(held.ClientKey, clientKey, StringComparison.Ordinal));
            _RecallRequested.RemoveWhere(key => !_Delegations.ContainsKey(key));
        }

        private void RemoveLocksWhereUnlocked(Predicate<NfsStateLock> predicate)
        {
            List<string> emptyFiles = new List<string>();
            foreach (KeyValuePair<string, List<NfsStateLock>> pair in _LocksByFile)
            {
                pair.Value.RemoveAll(predicate);
                if (pair.Value.Count == 0)
                {
                    emptyFiles.Add(pair.Key);
                }
            }

            for (int index = 0; index < emptyFiles.Count; index++)
            {
                _LocksByFile.Remove(emptyFiles[index]);
            }
        }

        private static void RemoveWhereUnlocked<TValue>(Dictionary<string, TValue> dictionary, Predicate<TValue> predicate)
        {
            List<string> keys = new List<string>();
            foreach (KeyValuePair<string, TValue> pair in dictionary)
            {
                if (predicate(pair.Value))
                {
                    keys.Add(pair.Key);
                }
            }

            for (int index = 0; index < keys.Count; index++)
            {
                dictionary.Remove(keys[index]);
            }
        }
    }
}
