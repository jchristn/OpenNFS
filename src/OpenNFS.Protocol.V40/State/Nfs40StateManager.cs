namespace OpenNFS.Protocol.V40.State
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;

    internal sealed class Nfs40StateManager : IOpenNfsServerStateSource, INfsFileStateParticipant
    {
        internal const string ClientIdentityPrefix = "nfs4.0:";
        internal const string ProtocolTag = "nfs4.0";

        private const int MaximumRememberedExpiredClients = 16384;
        private const int MaximumRememberedExpiredStateTokens = 65536;
        private const int MaximumRememberedClosedStates = 4096;

        private readonly Func<DateTimeOffset> _utcNow;
        private readonly TimeSpan _gracePeriodDuration;
        private readonly TimeSpan _leaseWindow;
        private readonly TimeSpan _storeLeaseMargin;
        private readonly TimeSpan _storeRenewScanInterval;
        private readonly INfsStateStore _store;
        private readonly NfsStateLimits _limits;
        private readonly string _instanceId;
        private readonly object _syncRoot = new object();
        private readonly SemaphoreSlim _flushGate = new SemaphoreSlim(1, 1);
        private readonly List<Func<CancellationToken, Task>> _pendingStoreWork = new List<Func<CancellationToken, Task>>();
        private readonly Dictionary<ulong, ClientRecord> _clientsById = new Dictionary<ulong, ClientRecord>();
        private readonly Dictionary<string, ClientRecord> _clientsByIdentity = new Dictionary<string, ClientRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, ClientRecord> _unconfirmedByIdentity = new Dictionary<string, ClientRecord>(StringComparer.Ordinal);
        private readonly HashSet<ulong> _expiredClientIds = new HashSet<ulong>();
        private readonly Queue<ulong> _expiredClientIdOrder = new Queue<ulong>();
        private readonly HashSet<string> _expiredStateTokens = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> _expiredStateTokenOrder = new Queue<string>();
        private readonly Dictionary<string, OpenOwnerRecord> _closedStateOwners = new Dictionary<string, OpenOwnerRecord>(StringComparer.Ordinal);
        private readonly Queue<string> _closedStateOrder = new Queue<string>();
        private readonly Dictionary<string, DelegationStateRecord> _delegationStatesByToken = new Dictionary<string, DelegationStateRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, OpenStateRecord> _statesByToken = new Dictionary<string, OpenStateRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, LockStateRecord> _lockStatesByToken = new Dictionary<string, LockStateRecord>(StringComparer.Ordinal);
        private readonly List<Nfs40ExpiredLockCleanup> _pendingExpiredLockCleanups = new List<Nfs40ExpiredLockCleanup>();
        private NfsGracePeriod? _grace;
        private DateTimeOffset _lastRenewScanUtc = DateTimeOffset.MinValue;
        private DateTimeOffset _lastExpirySweepUtc = DateTimeOffset.MinValue;
        private ulong _nextClientId;
        private ulong _nextConfirmToken = 1UL;
        private ulong _nextStateToken = 1UL;
        private long _openStateRemovalGeneration;
        private uint _stateEpoch;

        internal Nfs40StateManager(
            TimeSpan? leaseWindow = null,
            TimeSpan? gracePeriodDuration = null,
            Func<DateTimeOffset>? utcNow = null,
            NfsStateSettings? stateSettings = null)
        {
            NfsStateSettings resolvedStateSettings = stateSettings ?? new NfsStateSettings();
            TimeSpan resolvedLeaseWindow = leaseWindow ?? TimeSpan.FromMinutes(5);
            TimeSpan resolvedGracePeriodDuration = gracePeriodDuration ?? resolvedStateSettings.GracePeriod;
            if (resolvedLeaseWindow <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(leaseWindow),
                    resolvedLeaseWindow,
                    "The NFSv4 lease window must be greater than zero.");
            }

            if (resolvedGracePeriodDuration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(gracePeriodDuration),
                    resolvedGracePeriodDuration,
                    "The NFSv4 grace period duration must be greater than zero.");
            }

            _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
            _leaseWindow = resolvedLeaseWindow;
            _storeLeaseMargin = TimeSpan.FromTicks(resolvedLeaseWindow.Ticks / 4L);
            _storeRenewScanInterval = TimeSpan.FromTicks(resolvedLeaseWindow.Ticks / 8L);
            _gracePeriodDuration = resolvedGracePeriodDuration;
            _store = resolvedStateSettings.ResolvedStore;
            _limits = resolvedStateSettings.Limits;
            _instanceId = resolvedStateSettings.InstanceId;
            uint epoch = 0U;
            while (epoch == 0U)
            {
                epoch = BinaryPrimitives.ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));
            }

            _nextClientId = ((ulong)epoch << 32) | 1UL;
            _stateEpoch = CreateStateEpoch(0U);
            OpenNfsServerInstrumentation.StateSources.Register(this);
        }

        internal string InstanceId => _instanceId;

        internal INfsStateStore Store => _store;

        internal Nfs40ClientRegistrationResult RegisterClient(
            nfs_client_id4? client,
            cb_client4? callback,
            uint callbackIdent,
            string principal = "")
        {
            if (client?.verifier?.Value is not { Length: 8 } clientVerifier || client.id is null)
            {
                return new Nfs40ClientRegistrationResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (client.id.Length == 0)
            {
                return new Nfs40ClientRegistrationResult(nfsstat4.NFS4ERR_INVAL);
            }

            string identityKey = Convert.ToHexString(client.id);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                _clientsByIdentity.TryGetValue(identityKey, out ClientRecord? confirmed);
                _unconfirmedByIdentity.TryGetValue(identityKey, out ClientRecord? unconfirmed);

                // RFC 7530 16.33.5 and 9.1.2: a confirmed record of another principal is in use while it holds state
                // under an unexpired lease (expired clients were purged above); without state SETCLIENTID MUST succeed.
                if (confirmed is not null
                    && !string.Equals(confirmed.Principal, principal, StringComparison.Ordinal)
                    && confirmed.HasState)
                {
                    return new Nfs40ClientRegistrationResult(
                        nfsstat4.NFS4ERR_CLID_INUSE,
                        clientUsingNetId: confirmed.CallbackNetId,
                        clientUsingAddress: confirmed.CallbackAddress);
                }

                if (unconfirmed is not null)
                {
                    // RFC 7530 16.33.5: every case replaces an unconfirmed record for the same id.
                    RemoveClientUnlocked(unconfirmed);
                }

                byte[] confirmVerifier = CreateVerifierUnlocked(_nextConfirmToken++);
                string callbackNetId = callback?.cb_location?.r_netid ?? string.Empty;
                string callbackAddress = callback?.cb_location?.r_addr ?? string.Empty;
                uint callbackProgram = callback?.cb_program ?? 0U;
                if (confirmed is not null && confirmed.ClientVerifier.AsSpan().SequenceEqual(clientVerifier))
                {
                    // RFC 7530 16.33.5: the same verifier is a callback update; the unconfirmed { v, x, c, k, t } keeps the
                    // client ID c and the confirmed record's state, and only a new confirm verifier t != s is returned.
                    confirmed.PendingCallbackUpdate = new Nfs40PendingCallbackUpdate(
                        confirmVerifier,
                        principal,
                        callbackProgram,
                        callbackIdent,
                        callbackNetId,
                        callbackAddress);
                    return new Nfs40ClientRegistrationResult(nfsstat4.NFS4_OK, confirmed.ClientId, confirmVerifier);
                }

                if (confirmed is not null)
                {
                    // RFC 7530 16.33.5: a new verifier (a client reboot) also replaces a pending callback update.
                    confirmed.PendingCallbackUpdate = null;
                }

                // RFC 7530 16.33.5: no confirmed record, or a confirmed one with another verifier: an unconfirmed
                // { v, x, d, k, t } with a new client ID d and a new confirm verifier t.
                if (!MakeRoomForClientUnlocked())
                {
                    // NfsStateLimits.MaximumClients with every record confirmed: RFC 7530 Section 16.33 lists
                    // NFS4ERR_RESOURCE for SETCLIENTID (Section 13.1.10.1: the server is out of a resource).
                    return new Nfs40ClientRegistrationResult(nfsstat4.NFS4ERR_RESOURCE);
                }

                ClientRecord record = new ClientRecord(_nextClientId++, identityKey, client.id, now);
                record.StoreKey = StateStoreNfsLocking.CreateClientKey(
                    _instanceId,
                    "nfs4:" + record.ClientId.ToString(CultureInfo.InvariantCulture));
                record.ClientVerifier = clientVerifier.AsSpan().ToArray();
                record.Principal = principal;
                record.CallbackProgram = callbackProgram;
                record.CallbackIdent = callbackIdent;
                record.CallbackNetId = callbackNetId;
                record.CallbackAddress = callbackAddress;
                record.CurrentConfirmVerifier = confirmVerifier;
                record.IsConfirmed = false;
                _unconfirmedByIdentity.Add(identityKey, record);
                _clientsById.Add(record.ClientId, record);

                return new Nfs40ClientRegistrationResult(
                    nfsstat4.NFS4_OK,
                    record.ClientId,
                    record.CurrentConfirmVerifier);
            }
        }

        internal nfsstat4 ConfirmClient(clientid4? clientId, verifier4? confirmVerifier, string principal = "")
        {
            if (clientId is null || confirmVerifier?.Value is not { Length: 8 } confirmationBytes)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                if (!_clientsById.TryGetValue(clientId.Value, out ClientRecord? record))
                {
                    return nfsstat4.NFS4ERR_STALE_CLIENTID;
                }

                if (IsExpiredUnlocked(record, now))
                {
                    RemoveClientUnlocked(record);
                    return nfsstat4.NFS4ERR_EXPIRED;
                }

                if (record.IsConfirmed)
                {
                    Nfs40PendingCallbackUpdate? update = record.PendingCallbackUpdate;
                    if (update is not null && update.ConfirmVerifier.AsSpan().SequenceEqual(confirmationBytes))
                    {
                        if (!string.Equals(update.Principal, principal, StringComparison.Ordinal))
                        {
                            return nfsstat4.NFS4ERR_CLID_INUSE;
                        }

                        // RFC 7530 16.34.5: the callback update replaces the confirmed record's callback; its state stays.
                        record.CallbackProgram = update.CallbackProgram;
                        record.CallbackIdent = update.CallbackIdent;
                        record.CallbackNetId = update.CallbackNetId;
                        record.CallbackAddress = update.CallbackAddress;
                        record.CurrentConfirmVerifier = update.ConfirmVerifier;
                        record.Principal = update.Principal;
                        record.PendingCallbackUpdate = null;
                        record.LastRenewUtc = now;
                        return nfsstat4.NFS4_OK;
                    }

                    if (record.CurrentConfirmVerifier is not null
                        && record.CurrentConfirmVerifier.AsSpan().SequenceEqual(confirmationBytes))
                    {
                        if (!string.Equals(record.Principal, principal, StringComparison.Ordinal))
                        {
                            return nfsstat4.NFS4ERR_CLID_INUSE;
                        }

                        // RFC 7530 16.34.5: a retransmitted SETCLIENTID_CONFIRM of the confirmed record succeeds again.
                        record.LastRenewUtc = now;
                        return nfsstat4.NFS4_OK;
                    }

                    return nfsstat4.NFS4ERR_STALE_CLIENTID;
                }

                if (record.CurrentConfirmVerifier is null
                    || !record.CurrentConfirmVerifier.AsSpan().SequenceEqual(confirmationBytes))
                {
                    return nfsstat4.NFS4ERR_STALE_CLIENTID;
                }

                if (!string.Equals(record.Principal, principal, StringComparison.Ordinal))
                {
                    return nfsstat4.NFS4ERR_CLID_INUSE;
                }

                if (_clientsByIdentity.TryGetValue(record.IdentityKey, out ClientRecord? previous))
                {
                    // RFC 7530 16.34.5: confirming { v, x, d, k, t } beside a confirmed { u, x, c, l, s } is a client
                    // reboot; the server purges the state of c, whose stateids are then expired (RFC 7530 9.6.3).
                    RemoveClientUnlocked(previous);
                }

                _unconfirmedByIdentity.Remove(record.IdentityKey);
                _clientsByIdentity[record.IdentityKey] = record;
                record.IsConfirmed = true;
                record.LastRenewUtc = now;
                EnqueueClientRegistrationUnlocked(record);
                return nfsstat4.NFS4_OK;
            }
        }

        internal nfsstat4 RenewClient(clientid4? clientId)
        {
            if (clientId is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                if (!_clientsById.TryGetValue(clientId.Value, out ClientRecord? record))
                {
                    // RFC 7530 16.29.4: a client ID whose lease expired is NFS4ERR_EXPIRED, one never issued (or from an
                    // earlier server instance) NFS4ERR_STALE_CLIENTID.
                    return _expiredClientIds.Contains(clientId.Value)
                        ? nfsstat4.NFS4ERR_EXPIRED
                        : nfsstat4.NFS4ERR_STALE_CLIENTID;
                }

                if (IsExpiredUnlocked(record, now))
                {
                    RemoveClientUnlocked(record);
                    return nfsstat4.NFS4ERR_EXPIRED;
                }

                if (!record.IsConfirmed)
                {
                    return nfsstat4.NFS4ERR_STALE_CLIENTID;
                }

                record.LastRenewUtc = now;
                return nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// Finds the open-owner or lock-owner whose seqid <paramref name="operation"/> uses (RFC 7530 9.1.3), with that
        /// seqid; null for an operation without a seqid or an owner the server does not know.
        /// </summary>
        /// <param name="operation">The operation.</param>
        /// <returns>The owner and seqid, or null.</returns>
        internal Nfs40SeqidOwnerReference? FindSeqidOwner(nfs_argop4 operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            lock (_syncRoot)
            {
                switch (operation.argop)
                {
                    case nfs_opnum4.OP_OPEN:
                    {
                        OPEN4args? arguments = operation.opopen;
                        if (arguments?.seqid is null
                            || arguments.owner?.clientid is null
                            || arguments.owner.owner is null
                            || !_clientsById.TryGetValue(arguments.owner.clientid.Value, out ClientRecord? client)
                            || !client.OpenOwners.TryGetValue(Convert.ToHexString(arguments.owner.owner), out OpenOwnerRecord? owner))
                        {
                            return null;
                        }

                        return new Nfs40SeqidOwnerReference(owner, arguments.seqid.Value);
                    }

                    case nfs_opnum4.OP_OPEN_CONFIRM:
                        return FindOpenSeqidOwnerUnlocked(operation.opopen_confirm?.open_stateid, operation.opopen_confirm?.seqid);

                    case nfs_opnum4.OP_OPEN_DOWNGRADE:
                        return FindOpenSeqidOwnerUnlocked(operation.opopen_downgrade?.open_stateid, operation.opopen_downgrade?.seqid);

                    case nfs_opnum4.OP_CLOSE:
                        return FindOpenSeqidOwnerUnlocked(operation.opclose?.open_stateid, operation.opclose?.seqid);

                    case nfs_opnum4.OP_LOCK:
                    {
                        locker4? locker = operation.oplock?.locker;
                        if (locker?.new_lock_owner == true)
                        {
                            return FindOpenSeqidOwnerUnlocked(locker.open_owner?.open_stateid, locker.open_owner?.open_seqid);
                        }

                        return FindLockSeqidOwnerUnlocked(locker?.lock_owner?.lock_stateid, locker?.lock_owner?.lock_seqid);
                    }

                    case nfs_opnum4.OP_LOCKU:
                        return FindLockSeqidOwnerUnlocked(operation.oplocku?.lock_stateid, operation.oplocku?.seqid);

                    default:
                        return null;
                }
            }
        }

        /// <summary>
        /// RFC 7530 9.1.9: the reply the owner last gave, when <paramref name="request"/> repeats that request with the
        /// same seqid (the seqid just before the one the owner expects next).
        /// </summary>
        /// <param name="owner">The owner and the request's seqid.</param>
        /// <param name="request">The encoded operation.</param>
        /// <returns>The cached reply, or null.</returns>
        internal object? FindSeqidReplay(Nfs40SeqidOwnerReference owner, byte[] request)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(request);
            lock (_syncRoot)
            {
                Nfs40SeqidReplayEntry? entry = owner.LastReply;
                if (entry is null
                    || entry.SequenceId != owner.SequenceId
                    || owner.NextExpectedSequenceId != unchecked(owner.SequenceId + 1U)
                    || !BytesEqual(entry.Request, request)
                    || !_clientsById.TryGetValue(owner.Client.ClientId, out ClientRecord? client)
                    || !ReferenceEquals(client, owner.Client))
                {
                    return null;
                }

                return entry.Reply;
            }
        }

        /// <summary>
        /// Records the outcome of a seqid-bearing operation. RFC 7530 9.1.7: the client advances the seqid after every
        /// result except NFS4ERR_STALE_CLIENTID, NFS4ERR_STALE_STATEID, NFS4ERR_BAD_STATEID, NFS4ERR_BAD_SEQID,
        /// NFS4ERR_BADXDR, NFS4ERR_RESOURCE, NFS4ERR_NOFILEHANDLE and NFS4ERR_MOVED, so the server advances the owner's
        /// seqid for any other error the operation returned without doing so, and keeps the reply for a replay (9.1.9).
        /// </summary>
        /// <param name="owner">The owner and the request's seqid.</param>
        /// <param name="request">The encoded operation.</param>
        /// <param name="status">The operation's status.</param>
        /// <param name="reply">The reply to return to a replay.</param>
        internal void RecordSeqidOutcome(Nfs40SeqidOwnerReference owner, byte[] request, nfsstat4 status, object reply)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(reply);
            if (!AdvancesSequenceId(status))
            {
                return;
            }

            lock (_syncRoot)
            {
                if (owner.NextExpectedSequenceId == owner.SequenceId)
                {
                    owner.NextExpectedSequenceId = unchecked(owner.SequenceId + 1U);
                }

                if (owner.NextExpectedSequenceId == unchecked(owner.SequenceId + 1U))
                {
                    owner.LastReply = new Nfs40SeqidReplayEntry(owner.SequenceId, request, reply);
                }
            }
        }

        private static bool AdvancesSequenceId(nfsstat4 status)
        {
            switch (status)
            {
                case nfsstat4.NFS4ERR_STALE_CLIENTID:
                case nfsstat4.NFS4ERR_STALE_STATEID:
                case nfsstat4.NFS4ERR_BAD_STATEID:
                case nfsstat4.NFS4ERR_BAD_SEQID:
                case nfsstat4.NFS4ERR_BADXDR:
                case nfsstat4.NFS4ERR_RESOURCE:
                case nfsstat4.NFS4ERR_NOFILEHANDLE:
                case nfsstat4.NFS4ERR_MOVED:
                    return false;
                default:
                    return true;
            }
        }

        private Nfs40SeqidOwnerReference? FindOpenSeqidOwnerUnlocked(stateid4? stateId, seqid4? sequenceId)
        {
            if (sequenceId is null || stateId?.other is not { Length: 12 } tokenBytes)
            {
                return null;
            }

            string tokenKey = Convert.ToHexString(tokenBytes);
            if (_statesByToken.TryGetValue(tokenKey, out OpenStateRecord? state))
            {
                return new Nfs40SeqidOwnerReference(state.Owner, sequenceId.Value);
            }

            return _closedStateOwners.TryGetValue(tokenKey, out OpenOwnerRecord? closedOwner)
                ? new Nfs40SeqidOwnerReference(closedOwner, sequenceId.Value)
                : null;
        }

        private Nfs40SeqidOwnerReference? FindLockSeqidOwnerUnlocked(stateid4? stateId, seqid4? sequenceId)
        {
            if (sequenceId is null
                || stateId?.other is not { Length: 12 } tokenBytes
                || !_lockStatesByToken.TryGetValue(Convert.ToHexString(tokenBytes), out LockStateRecord? state))
            {
                return null;
            }

            return new Nfs40SeqidOwnerReference(state.Owner, sequenceId.Value);
        }

        private void RememberClosedStateUnlocked(OpenStateRecord stateRecord)
        {
            // RFC 7530 9.1.9 and 9.10: a CLOSE is answered again from the open-owner's last reply, so the open-owner of a
            // closed stateid stays findable for a while.
            if (_closedStateOwners.TryAdd(stateRecord.TokenKey, stateRecord.Owner))
            {
                _closedStateOrder.Enqueue(stateRecord.TokenKey);
                while (_closedStateOrder.Count > MaximumRememberedClosedStates)
                {
                    _closedStateOwners.Remove(_closedStateOrder.Dequeue());
                }
            }
        }

        void IOpenNfsServerStateSource.ReadState(OpenNfsServerStateCounts counts)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                counts.Nfs4Clients += _clientsById.Count;
                counts.Nfs4Opens += _statesByToken.Count;
                counts.Nfs4Locks += _lockStatesByToken.Count;
                counts.Nfs4Delegations += _delegationStatesByToken.Count;
                if (IsGracePeriodActiveUnlocked(now))
                {
                    counts.Nfs4GracePeriodsActive += 1;
                }
            }
        }

        internal TimeSpan LeaseWindow => _leaseWindow;

        /// <summary>
        /// Reaps every client whose lease ran out (RFC 7530 Section 9.6.3) without waiting for a request to arrive; the
        /// host locks the reaped clients held are queued for DrainExpiredLockCleanups.
        /// </summary>
        internal void ExpireLeases()
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
            }
        }

        /// <summary>Gets the number of client records, open-owners, lock-owners, and stateids held, for tests and diagnostics.</summary>
        internal int TotalRecordCount
        {
            get
            {
                lock (_syncRoot)
                {
                    int count = _clientsById.Count + _statesByToken.Count + _lockStatesByToken.Count + _delegationStatesByToken.Count;
                    foreach (ClientRecord client in _clientsById.Values)
                    {
                        count += client.OpenOwners.Count + client.LockOwners.Count;
                    }

                    return count;
                }
            }
        }

        /// <summary>Returns the client record for the client ID, or null; used by tests to observe reclamation.</summary>
        internal object? FindClientRecord(ulong clientId)
        {
            lock (_syncRoot)
            {
                return _clientsById.TryGetValue(clientId, out ClientRecord? record) ? record : null;
            }
        }

        internal bool IsGracePeriodActive()
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                return IsGracePeriodActiveUnlocked(now);
            }
        }

        internal void SimulateRecovery()
        {
            SimulateRecoveryAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        internal async Task SimulateRecoveryAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
            }

            await FlushStoreAsync(cancellationToken).ConfigureAwait(false);

            NfsGracePeriod grace = await _store.BeginGraceAsync(
                new NfsGraceRequest(NfsGraceReason.InstanceRestarted, new[] { _instanceId }, now, _gracePeriodDuration),
                cancellationToken).ConfigureAwait(false);

            lock (_syncRoot)
            {
                _statesByToken.Clear();
                _openStateRemovalGeneration++;
                _lockStatesByToken.Clear();
                _delegationStatesByToken.Clear();

                // RFC 7530 9.1.4.4 and 13.1.5.6: stateids issued before the restart are now from an earlier server
                // instance, so a new epoch makes them NFS4ERR_STALE_STATEID.
                _stateEpoch = CreateStateEpoch(_stateEpoch);

                foreach (ClientRecord client in _clientsById.Values)
                {
                    client.DelegationStateKeys.Clear();
                    client.OpenOwners.Clear();
                    client.LockOwners.Clear();
                    client.StateKeys.Clear();
                    client.LockStateKeys.Clear();
                    client.LastRenewUtc = now;
                    client.StoreExpiresUtc = null;
                    if (client.IsConfirmed)
                    {
                        EnqueueClientRegistrationUnlocked(client);
                    }
                }

                _grace = grace;
            }

            await FlushStoreAsync(cancellationToken).ConfigureAwait(false);
        }

        internal async Task RefreshGraceAsync(CancellationToken cancellationToken)
        {
            NfsGracePeriod? grace = await _store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            lock (_syncRoot)
            {
                _grace = grace;
            }
        }

        internal async Task<IReadOnlyList<Nfs40DelegationRecallInfo>> FlushStoreAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _flushGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Exception? firstFailure = null;
                while (true)
                {
                    Func<CancellationToken, Task>[] work;
                    lock (_syncRoot)
                    {
                        if (_pendingStoreWork.Count == 0)
                        {
                            break;
                        }

                        work = _pendingStoreWork.ToArray();
                        _pendingStoreWork.Clear();
                    }

                    for (int index = 0; index < work.Length; index++)
                    {
                        try
                        {
                            await work[index](cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            firstFailure ??= exception;
                        }
                    }
                }

                await RenewStoreLeasesAsync(cancellationToken).ConfigureAwait(false);
                await SweepExpiredStoreClientsAsync(cancellationToken).ConfigureAwait(false);
                IReadOnlyList<Nfs40DelegationRecallInfo> recalls =
                    await CollectRemoteRecallRequestsAsync(cancellationToken).ConfigureAwait(false);

                if (firstFailure is not null)
                {
                    throw new InvalidOperationException(
                        "The NFSv4.0 state store rejected a deferred state update: " + firstFailure.Message,
                        firstFailure);
                }

                return recalls;
            }
            finally
            {
                _flushGate.Release();
            }
        }

        /// <summary>
        /// Gets a counter that changes whenever open state is removed (CLOSE, lease expiry, recovery), so callers that track
        /// per-object open references know when to re-check them.
        /// </summary>
        internal long OpenStateRemovalGeneration
        {
            get
            {
                lock (_syncRoot)
                {
                    return _openStateRemovalGeneration;
                }
            }
        }

        /// <summary>
        /// Reports whether any open state is held under a file key, after removing expired clients.
        /// </summary>
        /// <param name="fileKey">The file key.</param>
        /// <returns>True when at least one open stateid refers to the file.</returns>
        internal bool HasOpenStateForFile(string fileKey)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                foreach (OpenStateRecord openState in _statesByToken.Values)
                {
                    if (string.Equals(openState.FileKey, fileKey, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Reports whether any open state is held for the file at a source path in any export, after removing expired
        /// clients.
        /// </summary>
        /// <param name="sourcePath">The host source path.</param>
        /// <returns>True when at least one open stateid refers to the file.</returns>
        public bool HoldsStateForSourcePath(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                foreach (OpenStateRecord openState in _statesByToken.Values)
                {
                    if (NfsStateSourcePaths.PathKeyNames(openState.FileKey, sourcePath))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Moves open, delegation, and lock state of a source path, and of every path below it, to another source path,
        /// so stateids keep naming the object after the server renames it or keeps it after a removal.
        /// </summary>
        /// <param name="fromSourcePath">The source path the state is held under.</param>
        /// <param name="toSourcePath">The source path to hold it under.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A completed task.</returns>
        public Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(fromSourcePath);
            ArgumentException.ThrowIfNullOrEmpty(toSourcePath);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_syncRoot)
            {
                foreach (OpenStateRecord openState in _statesByToken.Values)
                {
                    openState.FileKey = NfsStateSourcePaths.RebasePathKey(openState.FileKey, fromSourcePath, toSourcePath) ?? openState.FileKey;
                }

                foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
                {
                    delegation.FileKey = NfsStateSourcePaths.RebasePathKey(delegation.FileKey, fromSourcePath, toSourcePath) ?? delegation.FileKey;
                }

                foreach (LockStateRecord lockState in _lockStatesByToken.Values)
                {
                    lockState.FileKey = NfsStateSourcePaths.RebasePathKey(lockState.FileKey, fromSourcePath, toSourcePath) ?? lockState.FileKey;
                    string? movedTarget = NfsStateSourcePaths.Rebase(lockState.Target.SourcePath, fromSourcePath, toSourcePath, normalizeResult: false);
                    if (movedTarget is not null)
                    {
                        lockState.Target = new NfsFileHandleTarget(lockState.Target.ExportPath, movedTarget, lockState.Target.StableIdentity);
                    }
                }
            }

            return Task.CompletedTask;
        }

        internal IReadOnlyList<Nfs40ExpiredLockCleanup> DrainExpiredLockCleanups()
        {
            lock (_syncRoot)
            {
                if (_pendingExpiredLockCleanups.Count == 0)
                {
                    return Array.Empty<Nfs40ExpiredLockCleanup>();
                }

                Nfs40ExpiredLockCleanup[] drained = _pendingExpiredLockCleanups.ToArray();
                _pendingExpiredLockCleanups.Clear();
                return drained;
            }
        }

        internal async Task<Nfs40OpenStateTransitionResult> OpenAsync(
            clientid4? clientId,
            byte[] ownerBytes,
            seqid4? sequenceId,
            string fileKey,
            uint shareAccess,
            uint shareDeny,
            CancellationToken cancellationToken)
        {
            if (clientId is null || ownerBytes.Length == 0 || sequenceId is null)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BADXDR);
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();
            OpenStateRecord stateRecord;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 validationStatus = ValidateOpenUnlocked(
                    clientId.Value,
                    ownerBytes,
                    sequenceId.Value,
                    fileKey,
                    shareAccess,
                    shareDeny,
                    now,
                    out ClientRecord? clientRecord,
                    out OpenOwnerRecord? ownerRecord,
                    out IReadOnlyList<Nfs40DelegationRecallInfo> recallRequests);
                if (validationStatus != nfsstat4.NFS4_OK || clientRecord is null || ownerRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(validationStatus, recallRequests: recallRequests);
                }

                // RFC 7530 section 9.11: an OPEN by an open-owner that already has the file open upgrades that open.
                // The reply carries the same stateid "other" with its seqid incremented, and the share bits become the
                // union of the old and new ones. A new stateid here leaves the Linux client retrying OPEN forever.
                OpenStateRecord? existingRecord = FindConfirmedOpenUnlocked(ownerRecord, fileKey);
                if (existingRecord is not null)
                {
                    uint unionAccess = existingRecord.ShareAccess | shareAccess;
                    uint unionDeny = existingRecord.ShareDeny | shareDeny;
                    existingRecord.ShareAccess = unionAccess;
                    existingRecord.ShareDeny = unionDeny;
                    existingRecord.OpenModes |= CreateOpenModeBit(shareAccess, shareDeny);
                    existingRecord.StateSequenceId++;
                    ownerRecord.NextExpectedSequenceId++;
                    clientRecord.LastRenewUtc = now;
                    string openKey = CreateOpenStoreKey(existingRecord.TokenKey);
                    EnqueueStoreWorkUnlocked(token => _store.UpdateOpenAsync(openKey, unionAccess, unionDeny, token));
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4_OK, existingRecord.CreateStateId());
                }

                stateRecord = ReserveOpenStateUnlocked(clientRecord, ownerRecord, fileKey, shareAccess, shareDeny, requiresConfirmation: true, now);
            }

            NfsStateConflictKind conflict = await PublishOpenAsync(stateRecord, now, cancellationToken).ConfigureAwait(false);
            if (conflict != NfsStateConflictKind.None)
            {
                return new Nfs40OpenStateTransitionResult(
                    conflict == NfsStateConflictKind.Delegation
                        ? nfsstat4.NFS4ERR_DELAY
                        : nfsstat4.NFS4ERR_SHARE_DENIED);
            }

            return new Nfs40OpenStateTransitionResult(
                nfsstat4.NFS4_OK,
                stateRecord.CreateStateId(),
                requiresConfirmation: true);
        }

        internal async Task<nfsstat4> ValidateOpenAsync(
            clientid4? clientId,
            byte[] ownerBytes,
            seqid4? sequenceId,
            string fileKey,
            uint shareAccess,
            uint shareDeny,
            CancellationToken cancellationToken)
        {
            if (clientId is null || ownerBytes.Length == 0 || sequenceId is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();
            ClientRecord? clientRecord;
            OpenOwnerRecord? ownerRecord;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 status = ValidateOpenUnlocked(
                    clientId.Value,
                    ownerBytes,
                    sequenceId.Value,
                    fileKey,
                    shareAccess,
                    shareDeny,
                    now,
                    out clientRecord,
                    out ownerRecord,
                    out _);
                if (status != nfsstat4.NFS4_OK || clientRecord is null || ownerRecord is null)
                {
                    return status;
                }
            }

            await EnsureClientRegisteredAsync(clientRecord, cancellationToken).ConfigureAwait(false);
            NfsStateOpenResult result = await _store.CheckOpenAsync(
                new NfsStateOpen(
                    CreateOpenStoreKey("pending"),
                    fileKey,
                    clientRecord.StoreKey,
                    Convert.ToHexString(ownerBytes),
                    _instanceId,
                    shareAccess,
                    shareDeny),
                NfsStateConflictScope.OtherInstances,
                now,
                cancellationToken).ConfigureAwait(false);
            if (result.ConflictKind == NfsStateConflictKind.None)
            {
                return nfsstat4.NFS4_OK;
            }

            lock (_syncRoot)
            {
                ownerRecord.NextExpectedSequenceId++;
            }

            return result.ConflictKind == NfsStateConflictKind.Delegation
                ? nfsstat4.NFS4ERR_DELAY
                : nfsstat4.NFS4ERR_SHARE_DENIED;
        }

        internal async Task<Nfs40OpenStateTransitionResult> ReclaimOpenAsync(
            clientid4? clientId,
            byte[] ownerBytes,
            seqid4? sequenceId,
            string fileKey,
            uint shareAccess,
            uint shareDeny,
            CancellationToken cancellationToken)
        {
            if (clientId is null || ownerBytes.Length == 0 || sequenceId is null)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!IsValidShareAccess(shareAccess) || !IsValidShareDeny(shareDeny))
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_INVAL);
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();
            string ownerKey = Convert.ToHexString(ownerBytes);
            string identity;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                if (!IsGracePeriodActiveUnlocked(now))
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_NO_GRACE);
                }

                nfsstat4 clientStatus = ValidateConfirmedClientUnlocked(clientId.Value, now, out ClientRecord? clientRecord);
                if (clientStatus != nfsstat4.NFS4_OK || clientRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(clientStatus);
                }

                identity = CreateClientIdentity(clientRecord);
            }

            bool reclaimable = await _store.HasReclaimableOpenAsync(
                identity,
                ownerKey,
                fileKey,
                shareAccess,
                shareDeny,
                cancellationToken).ConfigureAwait(false);
            if (!reclaimable)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_RECLAIM_BAD);
            }

            OpenStateRecord stateRecord;
            lock (_syncRoot)
            {
                if (!IsGracePeriodActiveUnlocked(now))
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_NO_GRACE);
                }

                nfsstat4 clientStatus = ValidateConfirmedClientUnlocked(clientId.Value, now, out ClientRecord? clientRecord);
                if (clientStatus != nfsstat4.NFS4_OK || clientRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(clientStatus);
                }

                nfsstat4 capacityStatus = CheckOpenCapacityUnlocked(clientRecord, ownerKey, now);
                if (capacityStatus != nfsstat4.NFS4_OK)
                {
                    return new Nfs40OpenStateTransitionResult(capacityStatus);
                }

                if (!clientRecord.OpenOwners.TryGetValue(ownerKey, out OpenOwnerRecord? ownerRecord))
                {
                    ownerRecord = new OpenOwnerRecord(clientRecord, ownerKey, ownerBytes, sequenceId.Value);
                    ownerRecord.LastUsedUtc = now;
                    clientRecord.OpenOwners.Add(ownerKey, ownerRecord);
                }

                if (sequenceId.Value != ownerRecord.NextExpectedSequenceId)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                if (ConflictsUnlocked(fileKey, ownerRecord, shareAccess, shareDeny))
                {
                    ownerRecord.NextExpectedSequenceId++;
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_RECLAIM_CONFLICT);
                }

                stateRecord = ReserveOpenStateUnlocked(clientRecord, ownerRecord, fileKey, shareAccess, shareDeny, requiresConfirmation: false, now);
            }

            NfsStateConflictKind conflict = await PublishOpenAsync(stateRecord, now, cancellationToken).ConfigureAwait(false);
            if (conflict != NfsStateConflictKind.None)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_RECLAIM_CONFLICT);
            }

            return new Nfs40OpenStateTransitionResult(
                nfsstat4.NFS4_OK,
                stateRecord.CreateStateId());
        }

        internal Nfs40OpenStateTransitionResult ConfirmOpen(stateid4? stateId, seqid4? sequenceId, string? fileKey = null)
        {
            if (sequenceId is null)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BADXDR);
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupOpenStateUnlocked(stateId, now, out OpenStateRecord? stateRecord, fileKey);
                if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
                {
                    return new Nfs40OpenStateTransitionResult(ConsumeSequenceForOldStateIdUnlocked(stateId, sequenceId.Value));
                }

                if (lookupStatus != nfsstat4.NFS4_OK || stateRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(lookupStatus);
                }

                if (!stateRecord.RequiresConfirmation)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (sequenceId.Value != stateRecord.Owner.NextExpectedSequenceId)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                stateRecord.RequiresConfirmation = false;
                stateRecord.StateSequenceId++;
                stateRecord.Owner.NextExpectedSequenceId++;
                stateRecord.Owner.Client.LastRenewUtc = now;

                return new Nfs40OpenStateTransitionResult(
                    nfsstat4.NFS4_OK,
                    stateRecord.CreateStateId());
            }
        }

        internal Nfs40OpenStateTransitionResult DowngradeOpen(
            stateid4? stateId,
            seqid4? sequenceId,
            uint shareAccess,
            uint shareDeny,
            string? fileKey = null)
        {
            if (sequenceId is null)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BADXDR);
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupOpenStateUnlocked(stateId, now, out OpenStateRecord? stateRecord, fileKey);
                if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
                {
                    return new Nfs40OpenStateTransitionResult(ConsumeSequenceForOldStateIdUnlocked(stateId, sequenceId.Value));
                }

                if (lookupStatus != nfsstat4.NFS4_OK || stateRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(lookupStatus);
                }

                if (stateRecord.RequiresConfirmation)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (sequenceId.Value != stateRecord.Owner.NextExpectedSequenceId)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                // RFC 7530 section 9.1.7: NFS4ERR_INVAL is not one of the errors that leave the seqid unchanged, so the
                // open-owner seqid advances with the client's. RFC 7530 16.19.4: the new bits must be exactly the union of
                // the bits of some subset of the OPENs in effect, so a mode no OPEN asked for is NFS4ERR_INVAL.
                uint remainingModes = SelectOpenModesWithin(stateRecord.OpenModes, shareAccess, shareDeny);
                if (!IsValidShareAccess(shareAccess)
                    || !IsValidShareDeny(shareDeny)
                    || !UnionEquals(remainingModes, shareAccess, shareDeny))
                {
                    stateRecord.Owner.NextExpectedSequenceId++;
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_INVAL);
                }

                stateRecord.ShareAccess = shareAccess;
                stateRecord.ShareDeny = shareDeny;
                stateRecord.OpenModes = remainingModes;
                stateRecord.StateSequenceId++;
                stateRecord.Owner.NextExpectedSequenceId++;
                stateRecord.Owner.Client.LastRenewUtc = now;
                string openKey = CreateOpenStoreKey(stateRecord.TokenKey);
                EnqueueStoreWorkUnlocked(token => _store.UpdateOpenAsync(openKey, shareAccess, shareDeny, token));

                return new Nfs40OpenStateTransitionResult(
                    nfsstat4.NFS4_OK,
                    stateRecord.CreateStateId());
            }
        }

        internal Nfs40OpenStateTransitionResult CloseOpen(stateid4? stateId, seqid4? sequenceId, string? fileKey = null)
        {
            if (sequenceId is null)
            {
                return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BADXDR);
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupOpenStateUnlocked(stateId, now, out OpenStateRecord? stateRecord, fileKey);
                if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
                {
                    return new Nfs40OpenStateTransitionResult(ConsumeSequenceForOldStateIdUnlocked(stateId, sequenceId.Value));
                }

                if (lookupStatus != nfsstat4.NFS4_OK || stateRecord is null)
                {
                    return new Nfs40OpenStateTransitionResult(lookupStatus);
                }

                if (stateRecord.RequiresConfirmation)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (sequenceId.Value != stateRecord.Owner.NextExpectedSequenceId)
                {
                    return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                foreach (string lockStateKey in stateRecord.LockStateKeys)
                {
                    if (_lockStatesByToken.TryGetValue(lockStateKey, out LockStateRecord? lockState)
                        && lockState.HasActiveLocks)
                    {
                        // RFC 7530 section 9.1.7: NFS4ERR_LOCKS_HELD advances the open-owner seqid.
                        stateRecord.Owner.NextExpectedSequenceId++;
                        return new Nfs40OpenStateTransitionResult(nfsstat4.NFS4ERR_LOCKS_HELD);
                    }
                }

                stateRecord.StateSequenceId++;
                stateRecord.Owner.NextExpectedSequenceId++;
                stateRecord.Owner.Client.LastRenewUtc = now;

                foreach (string lockStateKey in new List<string>(stateRecord.LockStateKeys))
                {
                    RemoveLockStateUnlocked(lockStateKey);
                }

                foreach (string delegationStateKey in new List<string>(stateRecord.DelegationStateKeys))
                {
                    RemoveDelegationStateUnlocked(delegationStateKey);
                }

                RemoveOpenStateUnlocked(stateRecord);
                RememberClosedStateUnlocked(stateRecord);

                return new Nfs40OpenStateTransitionResult(
                    nfsstat4.NFS4_OK,
                    stateRecord.CreateStateId());
            }
        }

        internal async Task<Nfs40DelegationTransitionResult> TryGrantDelegationAsync(
            stateid4? openStateId,
            NfsDelegationKind delegationKind,
            CancellationToken cancellationToken)
        {
            if (delegationKind == NfsDelegationKind.None)
            {
                return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
            }

            DateTimeOffset now = GetUtcNow();
            OpenStateRecord? openState;
            byte[] stateToken;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupOpenStateUnlocked(openStateId, now, out openState);
                if (lookupStatus != nfsstat4.NFS4_OK || openState is null)
                {
                    return new Nfs40DelegationTransitionResult(lookupStatus);
                }

                if (ConflictingDelegationExistsUnlocked(openState.FileKey, openState.Owner.Client.ClientId))
                {
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                if (!CanGrantDelegationUnlocked(openState, delegationKind))
                {
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                stateToken = CreateStateTokenUnlocked(_nextStateToken++);
            }

            await EnsureClientRegisteredAsync(openState.Owner.Client, cancellationToken).ConfigureAwait(false);
            string delegationKey = CreateDelegationStoreKey(Convert.ToHexString(stateToken));
            bool recorded = await _store.TryAddDelegationAsync(
                new NfsStateDelegation(
                    delegationKey,
                    openState.FileKey,
                    openState.Owner.Client.StoreKey,
                    _instanceId,
                    delegationKind),
                now,
                cancellationToken).ConfigureAwait(false);
            if (!recorded)
            {
                return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
            }

            lock (_syncRoot)
            {
                if (!_statesByToken.TryGetValue(openState.TokenKey, out OpenStateRecord? currentOpenState)
                    || !ReferenceEquals(currentOpenState, openState))
                {
                    EnqueueStoreWorkUnlocked(token => _store.RemoveDelegationAsync(delegationKey, token));
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                DelegationStateRecord delegationState = new DelegationStateRecord(
                    stateToken,
                    openState.FileKey,
                    openState,
                    delegationKind);
                _delegationStatesByToken.Add(delegationState.TokenKey, delegationState);
                openState.DelegationStateKeys.Add(delegationState.TokenKey);
                openState.Owner.Client.DelegationStateKeys.Add(delegationState.TokenKey);
                openState.Owner.Client.LastRenewUtc = now;

                return new Nfs40DelegationTransitionResult(
                    nfsstat4.NFS4_OK,
                    new Nfs40DelegationState(
                        delegationState.CreateStateId(),
                        delegationState.Kind,
                        delegationState.RecallRequested,
                        delegationState.FileKey,
                        delegationState.Owner.Client.ClientId));
            }
        }

        internal Nfs40DelegationTransitionResult ReturnDelegation(stateid4? delegationStateId, string fileKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupDelegationStateUnlocked(delegationStateId, now, out DelegationStateRecord? delegationState);
                if (lookupStatus != nfsstat4.NFS4_OK || delegationState is null)
                {
                    return new Nfs40DelegationTransitionResult(lookupStatus);
                }

                if (!NfsStateFileKeys.AreSame(delegationState.FileKey, fileKey))
                {
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                Nfs40DelegationState returnedState = new Nfs40DelegationState(
                    delegationState.CreateStateId(),
                    delegationState.Kind,
                    delegationState.RecallRequested,
                    delegationState.FileKey,
                    delegationState.Owner.Client.ClientId);
                delegationState.Owner.Client.LastRenewUtc = now;
                RemoveDelegationStateUnlocked(delegationState.TokenKey);
                return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK, returnedState);
            }
        }

        internal IReadOnlyList<Nfs40DelegationRecallInfo> GetConflictingDelegationRecalls(
            string fileKey,
            ulong requestingClientId,
            uint requestedAccess,
            uint requestedDeny)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                CollectConflictingDelegationsUnlocked(
                    fileKey,
                    requestingClientId,
                    requestedAccess,
                    requestedDeny,
                    markRecallRequested: true,
                    out List<Nfs40DelegationRecallInfo>? recalls);
                return recalls is null
                    ? Array.Empty<Nfs40DelegationRecallInfo>()
                    : recalls;
            }
        }

        internal IReadOnlyList<Nfs40DelegationRecallInfo> GetDelegationsForFile(string fileKey, ulong requestingClientId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                List<Nfs40DelegationRecallInfo> recalls = new List<Nfs40DelegationRecallInfo>();
                foreach (DelegationStateRecord delegationState in _delegationStatesByToken.Values)
                {
                    if (delegationState.Owner.Client.ClientId == requestingClientId
                        || !NfsStateFileKeys.AreSame(delegationState.FileKey, fileKey))
                    {
                        continue;
                    }

                    delegationState.RecallRequested = true;
                    recalls.Add(
                        new Nfs40DelegationRecallInfo(
                            delegationState.FileKey,
                            delegationState.Owner.Client.ClientId,
                            delegationState.Kind,
                            delegationState.CreateStateId()));
                }

                return recalls;
            }
        }

        /// <summary>
        /// RFC 7530 section 9.6.2: during a grace period READ, WRITE, and SETATTR of size are refused with NFS4ERR_GRACE
        /// unless no state that may still be reclaimed could conflict with them. The store answers from its reclaim
        /// records; the requesting client's own records do not conflict.
        /// </summary>
        /// <param name="stateId">The stateid of the request, used only to identify the requesting client.</param>
        /// <param name="fileKey">The file key.</param>
        /// <param name="kind">Whether the request reads or writes.</param>
        /// <param name="offset">The first byte.</param>
        /// <param name="length">The byte count, or 0 for every byte to the end of the file.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>NFS4_OK, or NFS4ERR_GRACE.</returns>
        internal async Task<nfsstat4> CheckGraceIoAsync(
            stateid4? stateId,
            string fileKey,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();
            string? requesterIdentity = null;
            lock (_syncRoot)
            {
                if (stateId?.other is { Length: 12 } tokenBytes)
                {
                    string tokenKey = Convert.ToHexString(tokenBytes);
                    if (_statesByToken.TryGetValue(tokenKey, out OpenStateRecord? openState))
                    {
                        requesterIdentity = CreateClientIdentity(openState.Owner.Client);
                    }
                    else if (_lockStatesByToken.TryGetValue(tokenKey, out LockStateRecord? lockState))
                    {
                        requesterIdentity = CreateClientIdentity(lockState.Owner.Client);
                    }
                }
            }

            bool conflict = await _store.HasReclaimableConflictAsync(
                fileKey,
                requesterIdentity,
                kind,
                offset,
                length,
                now,
                cancellationToken).ConfigureAwait(false);
            return conflict ? nfsstat4.NFS4ERR_GRACE : nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// Validates the stateid of a WRITE; see <see cref="ValidateIoState"/>.
        /// </summary>
        /// <param name="stateId">The stateid from the request.</param>
        /// <param name="fileKey">The state key of the current file.</param>
        /// <returns>NFS4_OK or the error for the request.</returns>
        internal nfsstat4 ValidateWriteState(stateid4? stateId, string fileKey)
        {
            return ValidateIoState(stateId, fileKey, write: true);
        }

        /// <summary>
        /// Validates the stateid of a READ, a WRITE, or a SETATTR that sets the size (RFC 7530 9.1.4.4 to 9.1.4.6 and
        /// 9.1.6). The anonymous stateid is refused with NFS4ERR_LOCKED when an open denies the access; the READ bypass
        /// stateid is treated as anonymous for writes and lets a READ through. A stateid the server issued is checked for
        /// staleness, existence, the current file, expiry and seqid, then for the access mode of its open (a WRITE needs
        /// write access, NFS4ERR_OPENMODE otherwise; a READ on an open for write only is allowed, as 9.1.6 permits) and for
        /// a share reservation of another open that denies the access (NFS4ERR_LOCKED).
        /// </summary>
        /// <param name="stateId">The stateid from the request.</param>
        /// <param name="fileKey">The state key of the current file.</param>
        /// <param name="write">True for WRITE and SETATTR of size, false for READ.</param>
        /// <returns>NFS4_OK or the error for the request.</returns>
        internal nfsstat4 ValidateIoState(stateid4? stateId, string fileKey, bool write)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                if (stateId?.other is { Length: 12 } other && IsSpecialOther(other))
                {
                    bool anonymous = stateId.seqid == 0U && other[0] == 0;
                    bool readBypass = stateId.seqid == uint.MaxValue && other[0] == byte.MaxValue;
                    if (!anonymous && !readBypass)
                    {
                        return nfsstat4.NFS4ERR_BAD_STATEID;
                    }

                    if (readBypass && !write)
                    {
                        return nfsstat4.NFS4_OK;
                    }

                    return DeniedByShareReservationUnlocked(fileKey, null, write)
                        ? nfsstat4.NFS4ERR_LOCKED
                        : nfsstat4.NFS4_OK;
                }

                OpenStateRecord? openState = null;
                nfsstat4 status = CheckStateIdOtherUnlocked(stateId, out string tokenKey);
                if (status == nfsstat4.NFS4_OK)
                {
                    if (_statesByToken.ContainsKey(tokenKey))
                    {
                        status = LookupOpenStateUnlocked(stateId, now, out openState, fileKey);
                    }
                    else if (_lockStatesByToken.ContainsKey(tokenKey))
                    {
                        status = LookupLockStateUnlocked(stateId, now, out LockStateRecord? lockState, fileKey);
                        openState = lockState?.OpenState;
                    }
                    else if (_delegationStatesByToken.ContainsKey(tokenKey))
                    {
                        status = LookupDelegationStateUnlocked(stateId, now, out DelegationStateRecord? delegationState, fileKey);
                        openState = delegationState?.OpenState;
                    }
                    else
                    {
                        status = nfsstat4.NFS4ERR_BAD_STATEID;
                    }
                }

                if (status != nfsstat4.NFS4_OK || openState is null)
                {
                    return status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : status;
                }

                if (openState.RequiresConfirmation)
                {
                    return nfsstat4.NFS4ERR_BAD_STATEID;
                }

                if (write && !Writes(openState.ShareAccess))
                {
                    return nfsstat4.NFS4ERR_OPENMODE;
                }

                return DeniedByShareReservationUnlocked(fileKey, openState, write)
                    ? nfsstat4.NFS4ERR_LOCKED
                    : nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// RFC 7530 9.1.6: whether an open of the file other than <paramref name="requestingOpen"/> denies the access.
        /// </summary>
        private bool DeniedByShareReservationUnlocked(string fileKey, OpenStateRecord? requestingOpen, bool write)
        {
            foreach (OpenStateRecord existingState in _statesByToken.Values)
            {
                if (ReferenceEquals(existingState, requestingOpen)
                    || !NfsStateFileKeys.AreSame(existingState.FileKey, fileKey))
                {
                    continue;
                }

                if (write ? DeniesWrite(existingState.ShareDeny) : DeniesRead(existingState.ShareDeny))
                {
                    return true;
                }
            }

            return false;
        }

        internal async Task<nfsstat4> ValidateLockTestAsync(clientid4? clientId, byte[] ownerBytes, CancellationToken cancellationToken)
        {
            if (clientId is null || ownerBytes.Length == 0)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                if (IsGracePeriodActiveUnlocked(now))
                {
                    return nfsstat4.NFS4ERR_GRACE;
                }

                return ValidateConfirmedClientUnlocked(clientId.Value, now, out _);
            }
        }

        internal async Task<Nfs40LockPreparationResult> PrepareLockFromOpenAsync(
            stateid4? openStateId,
            seqid4? openSequenceId,
            clientid4? clientId,
            byte[] ownerBytes,
            seqid4? lockSequenceId,
            string fileKey,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            if (openSequenceId is null || clientId is null || lockSequenceId is null || ownerBytes.Length == 0)
            {
                return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BADXDR);
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();
            string ownerKey = Convert.ToHexString(ownerBytes);
            string identity;
            OpenStateRecord reclaimOpenState;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 status = ValidateLockFromOpenUnlocked(
                    openStateId,
                    openSequenceId.Value,
                    clientId.Value,
                    fileKey,
                    reclaim,
                    now,
                    out ClientRecord? clientRecord,
                    out OpenStateRecord? validatedOpenState);
                if (status != nfsstat4.NFS4_OK || clientRecord is null || validatedOpenState is null)
                {
                    return new Nfs40LockPreparationResult(status);
                }

                identity = CreateClientIdentity(clientRecord);
                reclaimOpenState = validatedOpenState;
            }

            if (reclaim
                && !await _store.HasReclaimableLockAsync(identity, ownerKey, fileKey, cancellationToken).ConfigureAwait(false))
            {
                lock (_syncRoot)
                {
                    reclaimOpenState.Owner.NextExpectedSequenceId++;
                }

                return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_RECLAIM_BAD);
            }

            lock (_syncRoot)
            {
                nfsstat4 status = ValidateLockFromOpenUnlocked(
                    openStateId,
                    openSequenceId.Value,
                    clientId.Value,
                    fileKey,
                    reclaim,
                    now,
                    out ClientRecord? clientRecord,
                    out OpenStateRecord? openState);
                if (status != nfsstat4.NFS4_OK || clientRecord is null || openState is null)
                {
                    return new Nfs40LockPreparationResult(status);
                }

                if (clientRecord.LockOwners.ContainsKey(ownerKey))
                {
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                if (clientRecord.LockOwners.Count >= _limits.MaximumLockOwnersPerClient)
                {
                    // NfsStateLimits.MaximumLockOwnersPerClient, checked before the host lock is taken. RFC 7530
                    // Section 16.10 lists NFS4ERR_RESOURCE for LOCK; Section 9.1.7 has it leave the seqids unchanged.
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_RESOURCE);
                }

                return new Nfs40LockPreparationResult(
                    nfsstat4.NFS4_OK,
                    new Nfs40PendingLockOperation(
                        clientRecord,
                        openState,
                        fileKey,
                        ownerBytes,
                        ownerKey,
                        existingLockOwner: null,
                        existingLockState: null,
                        consumesOpenSequenceId: true)
                    {
                        InitialLockSequenceId = lockSequenceId.Value,
                    });
            }
        }

        internal async Task<Nfs40LockPreparationResult> PrepareLockAsync(
            stateid4? lockStateId,
            seqid4? lockSequenceId,
            string fileKey,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            if (lockSequenceId is null)
            {
                return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BADXDR);
            }

            await RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                bool graceActive = IsGracePeriodActiveUnlocked(now);
                nfsstat4 lookupStatus = LookupLockStateUnlocked(lockStateId, now, out LockStateRecord? lockState);
                if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
                {
                    return new Nfs40LockPreparationResult(ConsumeSequenceForOldStateIdUnlocked(lockStateId, lockSequenceId.Value));
                }

                if (lookupStatus != nfsstat4.NFS4_OK || lockState is null)
                {
                    return new Nfs40LockPreparationResult(lookupStatus);
                }

                if (!NfsStateFileKeys.AreSame(lockState.FileKey, fileKey))
                {
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (lockSequenceId.Value != lockState.Owner.NextExpectedSequenceId)
                {
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                // RFC 7530 section 9.1.7: the client advances the seqid after NFS4ERR_GRACE and NFS4ERR_NO_GRACE, so the
                // server does too; the seqid is checked first.
                nfsstat4 graceStatus = reclaim
                    ? (graceActive ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NO_GRACE)
                    : (graceActive ? nfsstat4.NFS4ERR_GRACE : nfsstat4.NFS4_OK);
                if (graceStatus != nfsstat4.NFS4_OK)
                {
                    lockState.Owner.NextExpectedSequenceId++;
                    return new Nfs40LockPreparationResult(graceStatus);
                }

                return new Nfs40LockPreparationResult(
                    nfsstat4.NFS4_OK,
                    new Nfs40PendingLockOperation(
                        lockState.Owner.Client,
                        lockState.OpenState,
                        fileKey,
                        lockState.Owner.OwnerBytes,
                        lockState.Owner.OwnerKey,
                        lockState.Owner,
                        lockState,
                        consumesOpenSequenceId: false));
            }
        }

        internal Nfs40LockPreparationResult PrepareUnlock(
            stateid4? lockStateId,
            seqid4? lockSequenceId,
            string fileKey)
        {
            if (lockSequenceId is null)
            {
                return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BADXDR);
            }

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                nfsstat4 lookupStatus = LookupLockStateUnlocked(lockStateId, now, out LockStateRecord? lockState);
                if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
                {
                    return new Nfs40LockPreparationResult(ConsumeSequenceForOldStateIdUnlocked(lockStateId, lockSequenceId.Value));
                }

                if (lookupStatus != nfsstat4.NFS4_OK || lockState is null)
                {
                    return new Nfs40LockPreparationResult(lookupStatus);
                }

                if (!NfsStateFileKeys.AreSame(lockState.FileKey, fileKey))
                {
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (lockSequenceId.Value != lockState.Owner.NextExpectedSequenceId)
                {
                    return new Nfs40LockPreparationResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                return new Nfs40LockPreparationResult(
                    nfsstat4.NFS4_OK,
                    new Nfs40PendingLockOperation(
                        lockState.Owner.Client,
                        lockState.OpenState,
                        fileKey,
                        lockState.Owner.OwnerBytes,
                        lockState.Owner.OwnerKey,
                        lockState.Owner,
                        lockState,
                        consumesOpenSequenceId: false));
            }
        }

        internal Nfs40LockTransitionResult CommitLockGranted(Nfs40PendingLockOperation pendingOperation)
        {
            ArgumentNullException.ThrowIfNull(pendingOperation);

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                if (pendingOperation.ExistingLockState is not null && pendingOperation.ExistingLockOwner is not null)
                {
                    ApplyHeldRange(
                        pendingOperation.ExistingLockState.Ranges,
                        pendingOperation.Offset,
                        pendingOperation.Length,
                        pendingOperation.Exclusive);
                    pendingOperation.ExistingLockState.StateSequenceId++;
                    pendingOperation.ExistingLockOwner.NextExpectedSequenceId++;
                    pendingOperation.Client.LastRenewUtc = now;
                    EnqueueLockOwnerUpsertUnlocked(pendingOperation.ExistingLockState);
                    return new Nfs40LockTransitionResult(
                        nfsstat4.NFS4_OK,
                        pendingOperation.ExistingLockState.CreateStateId());
                }

                if (_statesByToken.TryGetValue(pendingOperation.OpenState.TokenKey, out OpenStateRecord? currentOpenState) is false
                    || !ReferenceEquals(currentOpenState, pendingOperation.OpenState))
                {
                    return new Nfs40LockTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (pendingOperation.ConsumesOpenSequenceId
                    && pendingOperation.OpenState.Owner.NextExpectedSequenceId == 0U)
                {
                    return new Nfs40LockTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                if (pendingOperation.Client.LockOwners.ContainsKey(pendingOperation.OwnerKey))
                {
                    return new Nfs40LockTransitionResult(nfsstat4.NFS4ERR_BAD_SEQID);
                }

                if (pendingOperation.Target is null)
                {
                    return new Nfs40LockTransitionResult(nfsstat4.NFS4ERR_SERVERFAULT);
                }

                LockOwnerRecord lockOwner = new LockOwnerRecord(
                    pendingOperation.Client,
                    pendingOperation.OwnerKey,
                    pendingOperation.OwnerBytes);
                pendingOperation.Client.LockOwners.Add(lockOwner.OwnerKey, lockOwner);

                byte[] stateToken = CreateStateTokenUnlocked(_nextStateToken++);
                LockStateRecord lockState = new LockStateRecord(
                    stateToken,
                    pendingOperation.FileKey,
                    pendingOperation.Target,
                    pendingOperation.Offset,
                    pendingOperation.Length,
                    pendingOperation.Exclusive,
                    pendingOperation.OpenState,
                    lockOwner);
                ApplyHeldRange(lockState.Ranges, pendingOperation.Offset, pendingOperation.Length, pendingOperation.Exclusive);
                _lockStatesByToken.Add(lockState.TokenKey, lockState);
                pendingOperation.Client.LockStateKeys.Add(lockState.TokenKey);
                pendingOperation.OpenState.LockStateKeys.Add(lockState.TokenKey);
                lockOwner.StateKeys.Add(lockState.TokenKey);
                lockOwner.NextExpectedSequenceId = unchecked(pendingOperation.InitialLockSequenceId + 1U);
                if (pendingOperation.ConsumesOpenSequenceId)
                {
                    pendingOperation.OpenState.Owner.NextExpectedSequenceId++;
                }

                pendingOperation.Client.LastRenewUtc = now;
                EnqueueLockOwnerUpsertUnlocked(lockState);
                return new Nfs40LockTransitionResult(nfsstat4.NFS4_OK, lockState.CreateStateId());
            }
        }

        /// <summary>
        /// Records that a prepared LOCK was refused (NFS4ERR_DENIED and similar): RFC 7530 section 9.1.7 has the client
        /// advance the seqid it used, so the open-owner seqid (new lock-owner) or the lock-owner seqid advances here too.
        /// </summary>
        /// <param name="pendingOperation">The prepared operation.</param>
        internal void CommitLockRefused(Nfs40PendingLockOperation pendingOperation)
        {
            ArgumentNullException.ThrowIfNull(pendingOperation);
            lock (_syncRoot)
            {
                if (pendingOperation.ExistingLockOwner is not null)
                {
                    pendingOperation.ExistingLockOwner.NextExpectedSequenceId++;
                }
                else if (pendingOperation.ConsumesOpenSequenceId)
                {
                    pendingOperation.OpenState.Owner.NextExpectedSequenceId++;
                }
            }
        }

        internal Nfs40LockTransitionResult CommitUnlock(Nfs40PendingLockOperation pendingOperation)
        {
            ArgumentNullException.ThrowIfNull(pendingOperation);

            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);

                if (pendingOperation.ExistingLockState is null || pendingOperation.ExistingLockOwner is null)
                {
                    return new Nfs40LockTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                // A partial LOCKU leaves the rest of the stateid's ranges held (RFC 7530 Section 16.12.4).
                RemoveHeldRange(pendingOperation.ExistingLockState.Ranges, pendingOperation.Offset, pendingOperation.Length);
                pendingOperation.ExistingLockState.StateSequenceId++;
                pendingOperation.ExistingLockOwner.NextExpectedSequenceId++;
                pendingOperation.Client.LastRenewUtc = now;
                if (pendingOperation.ExistingLockState.HasActiveLocks)
                {
                    EnqueueLockOwnerUpsertUnlocked(pendingOperation.ExistingLockState);
                }
                else
                {
                    EnqueueLockOwnerRemovalUnlocked(pendingOperation.ExistingLockState);
                }
                return new Nfs40LockTransitionResult(
                    nfsstat4.NFS4_OK,
                    pendingOperation.ExistingLockState.CreateStateId());
            }
        }

        /// <summary>
        /// RELEASE_LOCKOWNER (RFC 7530 16.37): releases the lock-owner's state when it holds no locks, renewing the
        /// client's lease. NFS4ERR_LOCKS_HELD when any of its lock stateids still holds a lock; a lock-owner the server does
        /// not know has nothing to release.
        /// </summary>
        /// <param name="clientId">Client ID of the lock-owner.</param>
        /// <param name="ownerBytes">Opaque owner.</param>
        /// <returns>The status.</returns>
        internal nfsstat4 ReleaseLockOwner(clientid4? clientId, byte[] ownerBytes)
        {
            ArgumentNullException.ThrowIfNull(ownerBytes);
            if (clientId is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 status = ValidateConfirmedClientUnlocked(clientId.Value, now, out ClientRecord? client);
                if (status != nfsstat4.NFS4_OK || client is null)
                {
                    return status;
                }

                client.LastRenewUtc = now;
                if (!client.LockOwners.TryGetValue(Convert.ToHexString(ownerBytes), out LockOwnerRecord? owner))
                {
                    return nfsstat4.NFS4_OK;
                }

                foreach (string stateKey in owner.StateKeys)
                {
                    if (_lockStatesByToken.TryGetValue(stateKey, out LockStateRecord? lockState) && lockState.HasActiveLocks)
                    {
                        return nfsstat4.NFS4ERR_LOCKS_HELD;
                    }
                }

                foreach (string stateKey in new List<string>(owner.StateKeys))
                {
                    RemoveLockStateUnlocked(stateKey);
                }

                client.LockOwners.Remove(owner.OwnerKey);
                return nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// The bit that stands for one OPEN's share_access and share_deny pair in <see cref="OpenStateRecord.OpenModes"/>.
        /// </summary>
        /// <param name="shareAccess">The share_access bits.</param>
        /// <param name="shareDeny">The share_deny bits.</param>
        /// <returns>The bit.</returns>
        internal static uint CreateOpenModeBit(uint shareAccess, uint shareDeny)
        {
            return 1U << (int)((shareAccess & 3U) | ((shareDeny & 3U) << 2));
        }

        private static uint SelectOpenModesWithin(uint openModes, uint shareAccess, uint shareDeny)
        {
            uint selected = 0U;
            for (int bit = 0; bit < 16; bit++)
            {
                uint modeAccess = (uint)bit & 3U;
                uint modeDeny = ((uint)bit >> 2) & 3U;
                if ((openModes & (1U << bit)) != 0U
                    && (modeAccess & ~shareAccess) == 0U
                    && (modeDeny & ~shareDeny) == 0U)
                {
                    selected |= 1U << bit;
                }
            }

            return selected;
        }

        private static bool UnionEquals(uint openModes, uint shareAccess, uint shareDeny)
        {
            uint unionAccess = 0U;
            uint unionDeny = 0U;
            for (int bit = 0; bit < 16; bit++)
            {
                if ((openModes & (1U << bit)) != 0U)
                {
                    unionAccess |= (uint)bit & 3U;
                    unionDeny |= ((uint)bit >> 2) & 3U;
                }
            }

            return openModes != 0U && unionAccess == shareAccess && unionDeny == shareDeny;
        }

        internal static bool IsValidShareAccess(uint shareAccess)
        {
            return shareAccess is 1U or 2U or 3U;
        }

        internal static bool IsValidShareDeny(uint shareDeny)
        {
            return (shareDeny & ~3U) == 0U;
        }

        internal DateTimeOffset GetUtcNow()
        {
            return _utcNow();
        }

        internal static byte[] CloneBytes(byte[] bytes)
        {
            return bytes.AsSpan().ToArray();
        }

        internal static stateid4 CreateStateId(uint sequenceId, byte[] token)
        {
            return new stateid4
            {
                seqid = sequenceId,
                other = CloneBytes(token),
            };
        }

        internal static bool Writes(uint shareAccess) => (shareAccess & (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_WRITE) != 0U;

        internal static string CreateClientIdentity(ClientRecord client)
        {
            return ClientIdentityPrefix + client.IdentityKey;
        }

        private bool IsExpiredUnlocked(ClientRecord client, DateTimeOffset now)
        {
            return now - client.LastRenewUtc > _leaseWindow;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            return left.AsSpan().SequenceEqual(right);
        }

        private static bool DeniesRead(uint shareDeny) => (shareDeny & (uint)Nfs40Constants.OPEN4_SHARE_DENY_READ) != 0U;

        private static bool DeniesWrite(uint shareDeny) => (shareDeny & (uint)Nfs40Constants.OPEN4_SHARE_DENY_WRITE) != 0U;

        private static bool Reads(uint shareAccess) => (shareAccess & (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_READ) != 0U;

        private static byte[] CreateVerifierUnlocked(ulong token)
        {
            byte[] verifier = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(verifier, token);
            return verifier;
        }

        /// <summary>
        /// RFC 7530 9.1.4.4 and 13.1.5.6: the first four bytes of every stateid "other" field carry the epoch of the
        /// server instance that issued it, so a stateid from an earlier instance is recognised as NFS4ERR_STALE_STATEID.
        /// The rest is a counter and random bytes.
        /// </summary>
        private byte[] CreateStateTokenUnlocked(ulong token)
        {
            byte[] stateToken = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(stateToken.AsSpan(0, 4), _stateEpoch);
            BinaryPrimitives.WriteUInt32BigEndian(stateToken.AsSpan(4, 4), unchecked((uint)token));
            RandomNumberGenerator.Fill(stateToken.AsSpan(8, 4));
            return stateToken;
        }

        /// <summary>
        /// Picks the stateid epoch of a server instance: its start time in seconds since 1970, and always later than the
        /// epoch before it, so a stateid carrying an earlier epoch comes from an earlier instance (RFC 7530 13.1.5.6).
        /// </summary>
        private static uint CreateStateEpoch(uint previous)
        {
            long seconds = Math.Clamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 2L, (long)uint.MaxValue - 1L);
            uint epoch = Math.Max((uint)seconds, previous + 1U);
            return epoch == uint.MaxValue ? uint.MaxValue - 1U : epoch;
        }

        private string CreateOpenStoreKey(string tokenKey)
        {
            return _instanceId + "|open|" + tokenKey;
        }

        private string CreateDelegationStoreKey(string tokenKey)
        {
            return _instanceId + "|delegation|" + tokenKey;
        }

        private void EnqueueStoreWorkUnlocked(Func<CancellationToken, Task> work)
        {
            _pendingStoreWork.Add(work);
        }

        private void EnqueueClientRegistrationUnlocked(ClientRecord client)
        {
            EnqueueStoreWorkUnlocked(token => EnsureClientRegisteredAsync(client, token));
        }

        private void EnqueueLockOwnerUpsertUnlocked(LockStateRecord lockState)
        {
            ClientRecord client = lockState.Owner.Client;
            NfsStateLockOwner record = new NfsStateLockOwner(client.StoreKey, lockState.Owner.OwnerKey, lockState.FileKey, _instanceId);
            EnqueueStoreWorkUnlocked(async token =>
            {
                await EnsureClientRegisteredAsync(client, token).ConfigureAwait(false);
                await _store.UpsertLockOwnerAsync(record, token).ConfigureAwait(false);
            });
        }

        private void EnqueueLockOwnerRemovalUnlocked(LockStateRecord lockState)
        {
            NfsStateLockOwner record = new NfsStateLockOwner(lockState.Owner.Client.StoreKey, lockState.Owner.OwnerKey, lockState.FileKey, _instanceId);
            EnqueueStoreWorkUnlocked(token => _store.RemoveLockOwnerAsync(record, token));
        }

        private async Task EnsureClientRegisteredAsync(ClientRecord client, CancellationToken cancellationToken)
        {
            DateTimeOffset expiresUtc;
            lock (_syncRoot)
            {
                if (client.StoreExpiresUtc.HasValue || !_clientsById.TryGetValue(client.ClientId, out ClientRecord? current) || !ReferenceEquals(current, client))
                {
                    return;
                }

                expiresUtc = client.LastRenewUtc + _leaseWindow + _storeLeaseMargin;
            }

            await WriteClientRecordAsync(client, expiresUtc, cancellationToken).ConfigureAwait(false);
        }

        private async Task WriteClientRecordAsync(ClientRecord client, DateTimeOffset expiresUtc, CancellationToken cancellationToken)
        {
            await _store.UpsertClientAsync(
                new NfsStateClient(client.StoreKey, CreateClientIdentity(client), _instanceId, ProtocolTag, expiresUtc),
                cancellationToken).ConfigureAwait(false);
            lock (_syncRoot)
            {
                if (!client.StoreExpiresUtc.HasValue || client.StoreExpiresUtc.Value < expiresUtc)
                {
                    client.StoreExpiresUtc = expiresUtc;
                }
            }
        }

        private async Task RenewStoreLeasesAsync(CancellationToken cancellationToken)
        {
            List<ClientRecord> renewals = new List<ClientRecord>();
            List<DateTimeOffset> expirations = new List<DateTimeOffset>();
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                if (now - _lastRenewScanUtc < _storeRenewScanInterval && now >= _lastRenewScanUtc)
                {
                    return;
                }

                _lastRenewScanUtc = now;
                TimeSpan lagThreshold = TimeSpan.FromTicks(_storeLeaseMargin.Ticks / 2L);
                foreach (ClientRecord client in _clientsById.Values)
                {
                    if (!client.IsConfirmed || !client.StoreExpiresUtc.HasValue)
                    {
                        continue;
                    }

                    DateTimeOffset target = client.LastRenewUtc + _leaseWindow + _storeLeaseMargin;
                    if (target - client.StoreExpiresUtc.Value >= lagThreshold)
                    {
                        renewals.Add(client);
                        expirations.Add(target);
                    }
                }
            }

            for (int index = 0; index < renewals.Count; index++)
            {
                await WriteClientRecordAsync(renewals[index], expirations[index], cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task SweepExpiredStoreClientsAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                if (now - _lastExpirySweepUtc < _leaseWindow && now >= _lastExpirySweepUtc)
                {
                    return;
                }

                _lastExpirySweepUtc = now;
            }

            IReadOnlyList<NfsStateClient> removed =
                await _store.RemoveExpiredClientsAsync(now, cancellationToken).ConfigureAwait(false);
            if (removed.Count == 0)
            {
                return;
            }

            // A store lease of one of this instance's clients ended (it stopped renewing): drop the local state as well, so
            // host locks are unlocked and retained objects are released exactly as for a local lease expiry.
            lock (_syncRoot)
            {
                List<ClientRecord> localClients = new List<ClientRecord>();
                for (int index = 0; index < removed.Count; index++)
                {
                    if (!string.Equals(removed[index].InstanceId, _instanceId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (ClientRecord client in _clientsById.Values)
                    {
                        if (string.Equals(client.StoreKey, removed[index].ClientKey, StringComparison.Ordinal))
                        {
                            localClients.Add(client);
                        }
                    }
                }

                for (int index = 0; index < localClients.Count; index++)
                {
                    RemoveClientUnlocked(localClients[index]);
                }

                OpenNfsServerInstrumentation.RecordLeaseExpirations(localClients.Count);
            }
        }

        private async Task<IReadOnlyList<Nfs40DelegationRecallInfo>> CollectRemoteRecallRequestsAsync(CancellationToken cancellationToken)
        {
            lock (_syncRoot)
            {
                if (_delegationStatesByToken.Count == 0)
                {
                    return Array.Empty<Nfs40DelegationRecallInfo>();
                }
            }

            IReadOnlyList<NfsStateDelegation> requests =
                await _store.GetRecallRequestsAsync(_instanceId, cancellationToken).ConfigureAwait(false);
            if (requests.Count == 0)
            {
                return Array.Empty<Nfs40DelegationRecallInfo>();
            }

            string prefix = CreateDelegationStoreKey(string.Empty);
            List<Nfs40DelegationRecallInfo> recalls = new List<Nfs40DelegationRecallInfo>();
            lock (_syncRoot)
            {
                for (int index = 0; index < requests.Count; index++)
                {
                    string key = requests[index].DelegationKey;
                    if (!key.StartsWith(prefix, StringComparison.Ordinal)
                        || !_delegationStatesByToken.TryGetValue(key.Substring(prefix.Length), out DelegationStateRecord? delegationState)
                        || delegationState.RecallRequested)
                    {
                        continue;
                    }

                    delegationState.RecallRequested = true;
                    recalls.Add(
                        new Nfs40DelegationRecallInfo(
                            delegationState.FileKey,
                            delegationState.Owner.Client.ClientId,
                            delegationState.Kind,
                            delegationState.CreateStateId()));
                }
            }

            return recalls;
        }

        private OpenStateRecord? FindConfirmedOpenUnlocked(OpenOwnerRecord ownerRecord, string fileKey)
        {
            foreach (OpenStateRecord candidate in _statesByToken.Values)
            {
                if (ReferenceEquals(candidate.Owner, ownerRecord)
                    && !candidate.RequiresConfirmation
                    && NfsStateFileKeys.AreSame(candidate.FileKey, fileKey))
                {
                    return candidate;
                }
            }

            return null;
        }

        private OpenStateRecord ReserveOpenStateUnlocked(
            ClientRecord clientRecord,
            OpenOwnerRecord ownerRecord,
            string fileKey,
            uint shareAccess,
            uint shareDeny,
            bool requiresConfirmation,
            DateTimeOffset now)
        {
            byte[] stateToken = CreateStateTokenUnlocked(_nextStateToken++);
            OpenStateRecord stateRecord = new OpenStateRecord(
                token: stateToken,
                fileKey: fileKey,
                owner: ownerRecord,
                shareAccess: shareAccess,
                shareDeny: shareDeny,
                requiresConfirmation: requiresConfirmation);
            _statesByToken.Add(stateRecord.TokenKey, stateRecord);
            clientRecord.StateKeys.Add(stateRecord.TokenKey);
            ownerRecord.OpenStateCount++;
            ownerRecord.LastUsedUtc = now;
            ownerRecord.NextExpectedSequenceId++;
            clientRecord.LastRenewUtc = now;
            return stateRecord;
        }

        private async Task<NfsStateConflictKind> PublishOpenAsync(OpenStateRecord stateRecord, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ClientRecord client = stateRecord.Owner.Client;
            NfsStateOpenResult result;
            try
            {
                await EnsureClientRegisteredAsync(client, cancellationToken).ConfigureAwait(false);
                result = await _store.TryAddOpenAsync(
                    new NfsStateOpen(
                        CreateOpenStoreKey(stateRecord.TokenKey),
                        stateRecord.FileKey,
                        client.StoreKey,
                        stateRecord.Owner.OwnerKey,
                        _instanceId,
                        stateRecord.ShareAccess,
                        stateRecord.ShareDeny),
                    NfsStateConflictScope.OtherInstances,
                    now,
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                WithdrawReservedOpen(stateRecord);
                throw;
            }

            if (!result.Succeeded)
            {
                WithdrawReservedOpen(stateRecord);
                return result.ConflictKind;
            }

            bool stillTracked;
            lock (_syncRoot)
            {
                stillTracked = _statesByToken.TryGetValue(stateRecord.TokenKey, out OpenStateRecord? current)
                    && ReferenceEquals(current, stateRecord);
                if (!stillTracked)
                {
                    string openKey = CreateOpenStoreKey(stateRecord.TokenKey);
                    EnqueueStoreWorkUnlocked(token => _store.RemoveOpenAsync(openKey, token));
                }
            }

            return NfsStateConflictKind.None;
        }

        private void WithdrawReservedOpen(OpenStateRecord stateRecord)
        {
            lock (_syncRoot)
            {
                if (_statesByToken.TryGetValue(stateRecord.TokenKey, out OpenStateRecord? current)
                    && ReferenceEquals(current, stateRecord))
                {
                    _statesByToken.Remove(stateRecord.TokenKey);
                    _openStateRemovalGeneration++;
                    stateRecord.Owner.Client.StateKeys.Remove(stateRecord.TokenKey);
                    stateRecord.Owner.OpenStateCount--;
                }
            }
        }

        private bool ConflictsUnlocked(
            string fileKey,
            OpenOwnerRecord requestingOwner,
            uint requestedAccess,
            uint requestedDeny)
        {
            // RFC 7530 9.9: share reservations are checked "with no exception for an existing OPEN for the same
            // open-owner", so an upgrade that asks for access its own open denies is refused too.
            foreach (OpenStateRecord existingState in _statesByToken.Values)
            {
                if (!NfsStateFileKeys.AreSame(existingState.FileKey, fileKey))
                {
                    continue;
                }

                if ((DeniesRead(existingState.ShareDeny) && Reads(requestedAccess))
                    || (DeniesWrite(existingState.ShareDeny) && Writes(requestedAccess))
                    || (DeniesRead(requestedDeny) && Reads(existingState.ShareAccess))
                    || (DeniesWrite(requestedDeny) && Writes(existingState.ShareAccess)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool CanGrantDelegationUnlocked(OpenStateRecord openState, NfsDelegationKind delegationKind)
        {
            if (delegationKind == NfsDelegationKind.Read)
            {
                if (!Reads(openState.ShareAccess) || Writes(openState.ShareAccess))
                {
                    return false;
                }

                foreach (LockStateRecord lockState in _lockStatesByToken.Values)
                {
                    if (lockState.HasActiveLocks
                        && !NfsStateFileKeys.AreSame(lockState.FileKey, openState.FileKey))
                    {
                        continue;
                    }

                    if (lockState.HasActiveLocks)
                    {
                        return false;
                    }
                }

                return true;
            }

            if (delegationKind == NfsDelegationKind.Write)
            {
                if (!Writes(openState.ShareAccess))
                {
                    return false;
                }

                foreach (OpenStateRecord existingState in _statesByToken.Values)
                {
                    if (ReferenceEquals(existingState, openState))
                    {
                        continue;
                    }

                    if (NfsStateFileKeys.AreSame(existingState.FileKey, openState.FileKey))
                    {
                        return false;
                    }
                }

                foreach (LockStateRecord lockState in _lockStatesByToken.Values)
                {
                    if (lockState.HasActiveLocks
                        && NfsStateFileKeys.AreSame(lockState.FileKey, openState.FileKey))
                    {
                        return false;
                    }
                }

                return true;
            }

            return false;
        }

        private bool ConflictingDelegationExistsUnlocked(string fileKey, ulong requestingClientId)
        {
            foreach (DelegationStateRecord delegationState in _delegationStatesByToken.Values)
            {
                if (delegationState.Owner.Client.ClientId == requestingClientId)
                {
                    continue;
                }

                if (NfsStateFileKeys.AreSame(delegationState.FileKey, fileKey))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryRecallConflictingDelegationsUnlocked(
            string fileKey,
            ulong requestingClientId,
            uint requestedAccess,
            uint requestedDeny,
            out List<Nfs40DelegationRecallInfo>? recallRequests)
        {
            CollectConflictingDelegationsUnlocked(
                fileKey,
                requestingClientId,
                requestedAccess,
                requestedDeny,
                markRecallRequested: true,
                out recallRequests);
            return recallRequests is not null && recallRequests.Count > 0;
        }

        private void CollectConflictingDelegationsUnlocked(
            string fileKey,
            ulong requestingClientId,
            uint requestedAccess,
            uint requestedDeny,
            bool markRecallRequested,
            out List<Nfs40DelegationRecallInfo>? recallRequests)
        {
            recallRequests = null;

            foreach (DelegationStateRecord delegationState in _delegationStatesByToken.Values)
            {
                if (delegationState.Owner.Client.ClientId == requestingClientId
                    || !NfsStateFileKeys.AreSame(delegationState.FileKey, fileKey)
                    || !DelegationConflictsWithOpenUnlocked(delegationState, requestedAccess, requestedDeny))
                {
                    continue;
                }

                if (markRecallRequested)
                {
                    delegationState.RecallRequested = true;
                }

                recallRequests ??= new List<Nfs40DelegationRecallInfo>();
                recallRequests.Add(
                    new Nfs40DelegationRecallInfo(
                        delegationState.FileKey,
                        delegationState.Owner.Client.ClientId,
                        delegationState.Kind,
                        delegationState.CreateStateId()));
            }
        }

        private static bool DelegationConflictsWithOpenUnlocked(
            DelegationStateRecord delegationState,
            uint requestedAccess,
            uint requestedDeny)
        {
            return delegationState.Kind switch
            {
                NfsDelegationKind.Read => Writes(requestedAccess) || DeniesRead(requestedDeny),
                NfsDelegationKind.Write => true,
                _ => false,
            };
        }

        private bool IsGracePeriodActiveUnlocked(DateTimeOffset now)
        {
            NfsGracePeriod? grace = _grace;
            if (grace is null)
            {
                return false;
            }

            if (!grace.IsActive(now))
            {
                _grace = null;
                long generation = grace.Generation;
                EnqueueStoreWorkUnlocked(async token => _ = await _store.EndGraceAsync(generation, token).ConfigureAwait(false));
                return false;
            }

            return true;
        }

        /// <summary>
        /// Keeps the client table within NfsStateLimits.MaximumClients: the caller has reaped expired clients, so the
        /// oldest unconfirmed record that holds no state (RFC 7530 Section 16.33.5) gives way. Returns false when no
        /// such record is left.
        /// </summary>
        private bool MakeRoomForClientUnlocked()
        {
            while (_clientsById.Count >= _limits.MaximumClients)
            {
                ClientRecord? oldest = null;
                foreach (ClientRecord candidate in _clientsById.Values)
                {
                    bool holdsState = candidate.StateKeys.Count > 0
                        || candidate.LockStateKeys.Count > 0
                        || candidate.DelegationStateKeys.Count > 0;
                    if (!candidate.IsConfirmed
                        && !holdsState
                        && (oldest is null || candidate.LastRenewUtc < oldest.LastRenewUtc))
                    {
                        oldest = candidate;
                    }
                }

                if (oldest is null)
                {
                    return false;
                }

                RemoveClientUnlocked(oldest);
            }

            return true;
        }

        /// <summary>
        /// NfsStateLimits.MaximumOpensPerClient and MaximumOpenOwnersPerClient for an OPEN by the given owner. An
        /// open-owner with no open stateid whose last use is a lease period old is released to make room (RFC 7530
        /// Section 9.1.10); a new OPEN by it later starts a fresh owner that needs OPEN_CONFIRM. RFC 7530 Section 16.16
        /// lists NFS4ERR_RESOURCE for OPEN, and Section 9.1.7 has it leave the open-owner seqid unchanged.
        /// </summary>
        private nfsstat4 CheckOpenCapacityUnlocked(ClientRecord clientRecord, string ownerKey, DateTimeOffset now)
        {
            if (clientRecord.StateKeys.Count >= _limits.MaximumOpensPerClient)
            {
                return nfsstat4.NFS4ERR_RESOURCE;
            }

            if (clientRecord.OpenOwners.ContainsKey(ownerKey) || clientRecord.OpenOwners.Count < _limits.MaximumOpenOwnersPerClient)
            {
                return nfsstat4.NFS4_OK;
            }

            List<string> idle = new List<string>();
            foreach (OpenOwnerRecord owner in clientRecord.OpenOwners.Values)
            {
                if (owner.OpenStateCount <= 0 && now - owner.LastUsedUtc >= _leaseWindow)
                {
                    idle.Add(owner.OwnerKey);
                }
            }

            for (int index = 0; index < idle.Count; index++)
            {
                clientRecord.OpenOwners.Remove(idle[index]);
            }

            return clientRecord.OpenOwners.Count < _limits.MaximumOpenOwnersPerClient
                ? nfsstat4.NFS4_OK
                : nfsstat4.NFS4ERR_RESOURCE;
        }

        private static ulong LastByteOf(ulong offset, ulong length)
        {
            // RFC 7530 Section 9.2: a length of all ones (and, for host requests, zero) runs to the end of the file.
            if (length == 0UL || length == ulong.MaxValue || offset > ulong.MaxValue - (length - 1UL))
            {
                return ulong.MaxValue;
            }

            return offset + length - 1UL;
        }

        private static void ApplyHeldRange(List<Nfs40HeldLockRange> ranges, ulong offset, ulong length, bool exclusive)
        {
            ulong first = offset;
            ulong last = LastByteOf(offset, length);
            RemoveHeldRange(ranges, offset, length);
            for (int index = ranges.Count - 1; index >= 0; index--)
            {
                Nfs40HeldLockRange held = ranges[index];
                bool touchesBelow = held.LastByte != ulong.MaxValue && held.LastByte + 1UL == first;
                bool touchesAbove = last != ulong.MaxValue && last + 1UL == held.FirstByte;
                if (held.Exclusive == exclusive && (touchesBelow || touchesAbove))
                {
                    first = Math.Min(first, held.FirstByte);
                    last = Math.Max(last, held.LastByte);
                    ranges.RemoveAt(index);
                }
            }

            ranges.Add(new Nfs40HeldLockRange(first, last, exclusive));
            ranges.Sort(static (left, right) => left.FirstByte.CompareTo(right.FirstByte));
        }

        private static void RemoveHeldRange(List<Nfs40HeldLockRange> ranges, ulong offset, ulong length)
        {
            ulong first = offset;
            ulong last = LastByteOf(offset, length);
            for (int index = ranges.Count - 1; index >= 0; index--)
            {
                Nfs40HeldLockRange held = ranges[index];
                if (held.LastByte < first || held.FirstByte > last)
                {
                    continue;
                }

                ranges.RemoveAt(index);
                if (held.FirstByte < first)
                {
                    ranges.Add(new Nfs40HeldLockRange(held.FirstByte, first - 1UL, held.Exclusive));
                }

                if (held.LastByte > last)
                {
                    ranges.Add(new Nfs40HeldLockRange(last + 1UL, held.LastByte, held.Exclusive));
                }
            }

            ranges.Sort(static (left, right) => left.FirstByte.CompareTo(right.FirstByte));
        }

        private void CleanupExpiredClientsUnlocked(DateTimeOffset now)
        {
            if (_clientsById.Count == 0)
            {
                return;
            }

            List<ClientRecord> expiredClients = new List<ClientRecord>();
            foreach (ClientRecord client in _clientsById.Values)
            {
                if (IsExpiredUnlocked(client, now))
                {
                    expiredClients.Add(client);
                }
            }

            for (int index = 0; index < expiredClients.Count; index++)
            {
                RemoveClientUnlocked(expiredClients[index]);
            }

            OpenNfsServerInstrumentation.RecordLeaseExpirations(expiredClients.Count);
        }

        private nfsstat4 ValidateLockFromOpenUnlocked(
            stateid4? openStateId,
            uint openSequenceId,
            ulong clientId,
            string fileKey,
            bool reclaim,
            DateTimeOffset now,
            out ClientRecord? clientRecord,
            out OpenStateRecord? openState)
        {
            clientRecord = null;
            nfsstat4 lookupStatus = LookupOpenStateUnlocked(openStateId, now, out openState);
            if (lookupStatus == nfsstat4.NFS4ERR_OLD_STATEID)
            {
                return ConsumeSequenceForOldStateIdUnlocked(openStateId, openSequenceId);
            }

            if (lookupStatus != nfsstat4.NFS4_OK || openState is null)
            {
                return lookupStatus;
            }

            if (openState.RequiresConfirmation
                || !NfsStateFileKeys.AreSame(openState.FileKey, fileKey)
                || clientId != openState.Owner.Client.ClientId)
            {
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            if (openSequenceId != openState.Owner.NextExpectedSequenceId)
            {
                return nfsstat4.NFS4ERR_BAD_SEQID;
            }

            nfsstat4 clientStatus = ValidateConfirmedClientUnlocked(clientId, now, out clientRecord);
            if (clientStatus != nfsstat4.NFS4_OK || clientRecord is null)
            {
                return clientStatus;
            }

            if (!ReferenceEquals(clientRecord, openState.Owner.Client))
            {
                clientRecord = null;
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            // RFC 7530 section 9.1.7: the seqid is checked first and advances on NFS4ERR_GRACE and NFS4ERR_NO_GRACE.
            bool graceActive = IsGracePeriodActiveUnlocked(now);
            nfsstat4 graceStatus = reclaim
                ? (graceActive ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NO_GRACE)
                : (graceActive ? nfsstat4.NFS4ERR_GRACE : nfsstat4.NFS4_OK);
            if (graceStatus != nfsstat4.NFS4_OK)
            {
                openState.Owner.NextExpectedSequenceId++;
                clientRecord = null;
                return graceStatus;
            }

            return nfsstat4.NFS4_OK;
        }

        private nfsstat4 ValidateOpenUnlocked(
            ulong clientId,
            byte[] ownerBytes,
            uint sequenceId,
            string fileKey,
            uint shareAccess,
            uint shareDeny,
            DateTimeOffset now,
            out ClientRecord? clientRecord,
            out OpenOwnerRecord? ownerRecord,
            out IReadOnlyList<Nfs40DelegationRecallInfo> recallRequests)
        {
            clientRecord = null;
            ownerRecord = null;
            recallRequests = Array.Empty<Nfs40DelegationRecallInfo>();

            nfsstat4 clientStatus = ValidateConfirmedClientUnlocked(clientId, now, out clientRecord);
            if (clientStatus != nfsstat4.NFS4_OK || clientRecord is null)
            {
                return clientStatus;
            }

            string ownerKey = Convert.ToHexString(ownerBytes);
            nfsstat4 capacityStatus = CheckOpenCapacityUnlocked(clientRecord, ownerKey, now);
            if (capacityStatus != nfsstat4.NFS4_OK)
            {
                return capacityStatus;
            }

            if (!clientRecord.OpenOwners.TryGetValue(ownerKey, out ownerRecord))
            {
                ownerRecord = new OpenOwnerRecord(clientRecord, ownerKey, ownerBytes, sequenceId);
                ownerRecord.LastUsedUtc = now;
                clientRecord.OpenOwners.Add(ownerKey, ownerRecord);
            }

            if (sequenceId != ownerRecord.NextExpectedSequenceId)
            {
                return nfsstat4.NFS4ERR_BAD_SEQID;
            }

            // RFC 7530 section 9.1.7: past the seqid check every error except the listed few advances the open-owner
            // seqid, because the client advances it.
            if (!IsValidShareAccess(shareAccess) || !IsValidShareDeny(shareDeny))
            {
                ownerRecord.NextExpectedSequenceId++;
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (IsGracePeriodActiveUnlocked(now))
            {
                ownerRecord.NextExpectedSequenceId++;
                return nfsstat4.NFS4ERR_GRACE;
            }

            if (TryRecallConflictingDelegationsUnlocked(
                fileKey,
                clientRecord.ClientId,
                shareAccess,
                shareDeny,
                out List<Nfs40DelegationRecallInfo>? pendingRecalls))
            {
                recallRequests = pendingRecalls is null
                    ? Array.Empty<Nfs40DelegationRecallInfo>()
                    : pendingRecalls;
                ownerRecord.NextExpectedSequenceId++;
                return nfsstat4.NFS4ERR_DELAY;
            }

            if (ConflictsUnlocked(fileKey, ownerRecord, shareAccess, shareDeny))
            {
                ownerRecord.NextExpectedSequenceId++;
                return nfsstat4.NFS4ERR_SHARE_DENIED;
            }

            return nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// RFC 7530 9.1.4.3 and 9.1.4.4: checks the "other" field of a stateid an operation needs to be one this server
        /// issued. A special stateid (all zeros or all ones) is NFS4ERR_BAD_STATEID where a real stateid is required, and
        /// a stateid whose epoch is not this instance's is NFS4ERR_STALE_STATEID.
        /// </summary>
        private nfsstat4 CheckStateIdOtherUnlocked(stateid4? stateId, out string tokenKey)
        {
            tokenKey = string.Empty;
            if (stateId?.other is not { Length: 12 } tokenBytes || IsSpecialOther(tokenBytes))
            {
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            uint epoch = BinaryPrimitives.ReadUInt32BigEndian(tokenBytes);
            if (epoch != _stateEpoch)
            {
                // RFC 7530 13.1.5.6 and 13.1.5.2: an earlier epoch is an earlier server instance; a later one was never
                // issued by any instance.
                return epoch < _stateEpoch ? nfsstat4.NFS4ERR_STALE_STATEID : nfsstat4.NFS4ERR_BAD_STATEID;
            }

            tokenKey = Convert.ToHexString(tokenBytes);
            return nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// RFC 7530 9.1.4.4 with the wraparound comparison of 9.1.3: a seqid later than the current one is
        /// NFS4ERR_BAD_STATEID, an earlier one NFS4ERR_OLD_STATEID.
        /// </summary>
        /// <summary>
        /// RFC 7530 9.1.7: NFS4ERR_OLD_STATEID is not one of the errors after which the client keeps its seqid, so a
        /// seqid-bearing request whose stateid is older than the current one still consumes the open-owner or lock-owner
        /// seqid. A wrong seqid is NFS4ERR_BAD_SEQID first.
        /// </summary>
        private nfsstat4 ConsumeSequenceForOldStateIdUnlocked(stateid4? stateId, uint sequenceId)
        {
            string tokenKey = Convert.ToHexString(stateId!.other!);
            if (_statesByToken.TryGetValue(tokenKey, out OpenStateRecord? openState))
            {
                if (sequenceId != openState.Owner.NextExpectedSequenceId)
                {
                    return nfsstat4.NFS4ERR_BAD_SEQID;
                }

                openState.Owner.NextExpectedSequenceId++;
            }
            else if (_lockStatesByToken.TryGetValue(tokenKey, out LockStateRecord? lockState))
            {
                if (sequenceId != lockState.Owner.NextExpectedSequenceId)
                {
                    return nfsstat4.NFS4ERR_BAD_SEQID;
                }

                lockState.Owner.NextExpectedSequenceId++;
            }

            return nfsstat4.NFS4ERR_OLD_STATEID;
        }

        private static nfsstat4 CompareStateSequenceId(uint presented, uint current)
        {
            int distance = unchecked((int)(presented - current));
            if (distance == 0)
            {
                return nfsstat4.NFS4_OK;
            }

            return distance < 0 ? nfsstat4.NFS4ERR_OLD_STATEID : nfsstat4.NFS4ERR_BAD_STATEID;
        }

        private static bool IsSpecialOther(byte[] other)
        {
            bool allZeros = true;
            bool allOnes = true;
            for (int index = 0; index < other.Length; index++)
            {
                allZeros &= other[index] == 0;
                allOnes &= other[index] == byte.MaxValue;
            }

            return allZeros || allOnes;
        }

        private nfsstat4 LookupOpenStateUnlocked(
            stateid4? stateId,
            DateTimeOffset now,
            out OpenStateRecord? stateRecord,
            string? fileKey = null)
        {
            stateRecord = null;

            nfsstat4 otherStatus = CheckStateIdOtherUnlocked(stateId, out string tokenKey);
            if (otherStatus != nfsstat4.NFS4_OK)
            {
                return otherStatus;
            }

            if (!_statesByToken.TryGetValue(tokenKey, out stateRecord))
            {
                return UnknownStateTokenStatusUnlocked(tokenKey);
            }

            if (!BytesEqual(stateRecord.Token, stateId!.other!)
                || (fileKey is not null && !NfsStateFileKeys.AreSame(stateRecord.FileKey, fileKey)))
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            ClientRecord client = stateRecord.Owner.Client;
            if (IsExpiredUnlocked(client, now))
            {
                RemoveClientUnlocked(client);
                stateRecord = null;
                return nfsstat4.NFS4ERR_EXPIRED;
            }

            if (!client.IsConfirmed)
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            nfsstat4 sequenceStatus = CompareStateSequenceId(stateId.seqid, stateRecord.StateSequenceId);
            if (sequenceStatus != nfsstat4.NFS4_OK)
            {
                stateRecord = null;
                return sequenceStatus;
            }

            return nfsstat4.NFS4_OK;
        }

        private nfsstat4 LookupLockStateUnlocked(
            stateid4? stateId,
            DateTimeOffset now,
            out LockStateRecord? stateRecord,
            string? fileKey = null)
        {
            stateRecord = null;

            nfsstat4 otherStatus = CheckStateIdOtherUnlocked(stateId, out string tokenKey);
            if (otherStatus != nfsstat4.NFS4_OK)
            {
                return otherStatus;
            }

            if (!_lockStatesByToken.TryGetValue(tokenKey, out stateRecord))
            {
                return UnknownStateTokenStatusUnlocked(tokenKey);
            }

            if (!BytesEqual(stateRecord.Token, stateId!.other!)
                || (fileKey is not null && !NfsStateFileKeys.AreSame(stateRecord.FileKey, fileKey)))
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            ClientRecord client = stateRecord.Owner.Client;
            if (IsExpiredUnlocked(client, now))
            {
                RemoveClientUnlocked(client);
                stateRecord = null;
                return nfsstat4.NFS4ERR_EXPIRED;
            }

            if (!client.IsConfirmed)
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            nfsstat4 sequenceStatus = CompareStateSequenceId(stateId.seqid, stateRecord.StateSequenceId);
            if (sequenceStatus != nfsstat4.NFS4_OK)
            {
                stateRecord = null;
                return sequenceStatus;
            }

            return nfsstat4.NFS4_OK;
        }

        private nfsstat4 LookupDelegationStateUnlocked(
            stateid4? stateId,
            DateTimeOffset now,
            out DelegationStateRecord? stateRecord,
            string? fileKey = null)
        {
            stateRecord = null;

            nfsstat4 otherStatus = CheckStateIdOtherUnlocked(stateId, out string tokenKey);
            if (otherStatus != nfsstat4.NFS4_OK)
            {
                return otherStatus;
            }

            if (!_delegationStatesByToken.TryGetValue(tokenKey, out stateRecord))
            {
                return UnknownStateTokenStatusUnlocked(tokenKey);
            }

            if (!BytesEqual(stateRecord.Token, stateId!.other!)
                || (fileKey is not null && !NfsStateFileKeys.AreSame(stateRecord.FileKey, fileKey)))
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            ClientRecord client = stateRecord.Owner.Client;
            if (IsExpiredUnlocked(client, now))
            {
                RemoveClientUnlocked(client);
                stateRecord = null;
                return nfsstat4.NFS4ERR_EXPIRED;
            }

            if (!client.IsConfirmed)
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            nfsstat4 sequenceStatus = CompareStateSequenceId(stateId.seqid, stateRecord.StateSequenceId);
            if (sequenceStatus != nfsstat4.NFS4_OK)
            {
                stateRecord = null;
                return sequenceStatus;
            }

            return nfsstat4.NFS4_OK;
        }

        private void RemoveClientUnlocked(ClientRecord client)
        {
            foreach (string stateKey in client.DelegationStateKeys)
            {
                _delegationStatesByToken.Remove(stateKey);
            }

            foreach (string stateKey in client.StateKeys)
            {
                _statesByToken.Remove(stateKey);
                _openStateRemovalGeneration++;
            }

            foreach (string stateKey in client.LockStateKeys)
            {
                if (_lockStatesByToken.TryGetValue(stateKey, out LockStateRecord? lockState))
                {
                    // Release every range the stateid still holds, not only the first one it locked: none of them may
                    // outlive the lease (RFC 7530 Section 9.6.3). A range that runs to the end of the file is released
                    // with the all-ones length the client used (RFC 7530 Section 9.2).
                    for (int rangeIndex = 0; rangeIndex < lockState.Ranges.Count; rangeIndex++)
                    {
                        Nfs40HeldLockRange range = lockState.Ranges[rangeIndex];
                        ulong length = range.LastByte == ulong.MaxValue
                            ? ulong.MaxValue
                            : range.LastByte - range.FirstByte + 1UL;
                        _pendingExpiredLockCleanups.Add(
                            new Nfs40ExpiredLockCleanup(
                                lockState.Target,
                                client.ClientId,
                                lockState.Owner.OwnerBytes,
                                range.FirstByte,
                                length,
                                range.Exclusive));
                    }

                    _lockStatesByToken.Remove(stateKey);
                }
            }

            if (client.IsConfirmed)
            {
                // RFC 7530 9.6.3 and 16.29.4: the client ID and stateids of a confirmed client whose state is purged stay
                // recognizable, so their use is NFS4ERR_EXPIRED rather than NFS4ERR_STALE_CLIENTID or NFS4ERR_BAD_STATEID.
                RememberExpiredClientUnlocked(client);
            }

            _clientsById.Remove(client.ClientId);
            if (_clientsByIdentity.TryGetValue(client.IdentityKey, out ClientRecord? confirmedRecord)
                && ReferenceEquals(confirmedRecord, client))
            {
                _clientsByIdentity.Remove(client.IdentityKey);
            }

            if (_unconfirmedByIdentity.TryGetValue(client.IdentityKey, out ClientRecord? unconfirmedRecord)
                && ReferenceEquals(unconfirmedRecord, client))
            {
                _unconfirmedByIdentity.Remove(client.IdentityKey);
            }

            string storeKey = client.StoreKey;
            EnqueueStoreWorkUnlocked(token => _store.RemoveClientAsync(storeKey, token));
        }

        private void RemoveOpenStateUnlocked(OpenStateRecord stateRecord)
        {
            if (_statesByToken.Remove(stateRecord.TokenKey))
            {
                stateRecord.Owner.OpenStateCount--;
                stateRecord.Owner.LastUsedUtc = GetUtcNow();
            }

            _openStateRemovalGeneration++;
            stateRecord.Owner.Client.StateKeys.Remove(stateRecord.TokenKey);
            string openKey = CreateOpenStoreKey(stateRecord.TokenKey);
            EnqueueStoreWorkUnlocked(token => _store.RemoveOpenAsync(openKey, token));
        }

        private void RemoveDelegationStateUnlocked(string stateKey)
        {
            if (!_delegationStatesByToken.TryGetValue(stateKey, out DelegationStateRecord? delegationState))
            {
                return;
            }

            _delegationStatesByToken.Remove(stateKey);
            delegationState.OpenState.DelegationStateKeys.Remove(stateKey);
            delegationState.Owner.Client.DelegationStateKeys.Remove(stateKey);
            string delegationKey = CreateDelegationStoreKey(stateKey);
            EnqueueStoreWorkUnlocked(token => _store.RemoveDelegationAsync(delegationKey, token));
        }

        private void RemoveLockStateUnlocked(string stateKey)
        {
            if (!_lockStatesByToken.TryGetValue(stateKey, out LockStateRecord? lockState))
            {
                return;
            }

            _lockStatesByToken.Remove(stateKey);
            lockState.OpenState.LockStateKeys.Remove(stateKey);
            lockState.Owner.StateKeys.Remove(stateKey);
            lockState.Owner.Client.LockStateKeys.Remove(stateKey);
            EnqueueLockOwnerRemovalUnlocked(lockState);

            if (lockState.Owner.StateKeys.Count == 0)
            {
                lockState.Owner.Client.LockOwners.Remove(lockState.Owner.OwnerKey);
            }
        }

        private nfsstat4 ValidateConfirmedClientUnlocked(
            ulong clientId,
            DateTimeOffset now,
            out ClientRecord? clientRecord)
        {
            clientRecord = null;

            if (!_clientsById.TryGetValue(clientId, out ClientRecord? record))
            {
                return _expiredClientIds.Contains(clientId)
                    ? nfsstat4.NFS4ERR_EXPIRED
                    : nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            if (IsExpiredUnlocked(record, now))
            {
                RemoveClientUnlocked(record);
                return nfsstat4.NFS4ERR_EXPIRED;
            }

            if (!record.IsConfirmed)
            {
                return nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            clientRecord = record;
            return nfsstat4.NFS4_OK;
        }

        private void RememberExpiredClientUnlocked(ClientRecord client)
        {
            if (_expiredClientIds.Add(client.ClientId))
            {
                _expiredClientIdOrder.Enqueue(client.ClientId);
                while (_expiredClientIdOrder.Count > MaximumRememberedExpiredClients)
                {
                    _expiredClientIds.Remove(_expiredClientIdOrder.Dequeue());
                }
            }

            RememberExpiredStateTokensUnlocked(client.StateKeys);
            RememberExpiredStateTokensUnlocked(client.LockStateKeys);
            RememberExpiredStateTokensUnlocked(client.DelegationStateKeys);
        }

        private void RememberExpiredStateTokensUnlocked(IEnumerable<string> stateKeys)
        {
            foreach (string stateKey in stateKeys)
            {
                if (_expiredStateTokens.Add(stateKey))
                {
                    _expiredStateTokenOrder.Enqueue(stateKey);
                }
            }

            while (_expiredStateTokenOrder.Count > MaximumRememberedExpiredStateTokens)
            {
                _expiredStateTokens.Remove(_expiredStateTokenOrder.Dequeue());
            }
        }

        private nfsstat4 UnknownStateTokenStatusUnlocked(string tokenKey)
        {
            return _expiredStateTokens.Contains(tokenKey)
                ? nfsstat4.NFS4ERR_EXPIRED
                : nfsstat4.NFS4ERR_BAD_STATEID;
        }
    }
}
