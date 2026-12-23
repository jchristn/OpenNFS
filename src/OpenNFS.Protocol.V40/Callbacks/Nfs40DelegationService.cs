namespace OpenNFS.Protocol.V40.Callbacks
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.State;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.Delegations;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;

    /// <summary>
    /// Runs the server side of NFSv4.0 delegations (RFC 7530 Sections 10.2 to 10.4): probes each client's callback path
    /// with CB_NULL, sends CB_RECALL for every delegation marked for recall and retries it, revokes a delegation that is
    /// not returned within the recall timeout, reads the recall requests other instances leave in the state store, and
    /// asks a write delegation holder for its attributes with CB_GETATTR. Thread safe.
    /// </summary>
    internal sealed class Nfs40DelegationService : INfsDelegationListener, IDisposable
    {
        private static readonly TimeSpan _MinimumTick = TimeSpan.FromMilliseconds(50);

        private static readonly TimeSpan ConfirmProbeWait = TimeSpan.FromSeconds(1);
        private readonly OpenNfsServer _Server;
        private readonly Nfs40StateManager _StateManager;
        private readonly NfsDelegationSettings _Settings;
        private readonly object _SyncRoot = new object();
        private readonly Dictionary<ulong, Nfs40CallbackClient> _Clients = new Dictionary<ulong, Nfs40CallbackClient>();
        private readonly Dictionary<ulong, DateTimeOffset> _LastProbeUtc = new Dictionary<ulong, DateTimeOffset>();
        private readonly Timer? _Timer;
        private DateTimeOffset _LastRemotePollUtc = DateTimeOffset.MinValue;
        private int _Running;
        private int _RunRequested;
        private bool _Disposed;

        internal Nfs40DelegationService(OpenNfsServer server, Nfs40StateManager stateManager)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(stateManager);
            _Server = server;
            _StateManager = stateManager;
            _Settings = server.Settings.Delegations;
            _StateManager.DelegationSettings = _Settings;
            Enabled = server.Settings.DelegationsEnabled;
            if (!Enabled)
            {
                return;
            }

            server.DelegationListeners.Register(this);
            TimeSpan tick = Min(_Settings.RecallRetryInterval, _Settings.RemoteRecallPollInterval);
            tick = Min(tick, TimeSpan.FromSeconds(1));
            if (tick < _MinimumTick)
            {
                tick = _MinimumTick;
            }

            WeakReference<Nfs40DelegationService> weak = new WeakReference<Nfs40DelegationService>(this);
            _Timer = new Timer(static state => OnTick((WeakReference<Nfs40DelegationService>)state!), weak, tick, tick);
        }

        /// <summary>
        /// Gets a value indicating whether this listener grants delegations.
        /// </summary>
        internal bool Enabled { get; }

        /// <inheritdoc />
        public Task<int> RecallForExternalChangeAsync(NfsFileHandleTarget target, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enabled)
            {
                return Task.FromResult(0);
            }

            string fileKey = NfsStateFileKeys.Create(target, _Server.Settings.UsesOpaqueIdentity);
            IReadOnlyList<Nfs40DelegationRecallInfo> recalls =
                _StateManager.RequestExternalRecalls(fileKey, reason == NfsDelegationRecallReason.Read);
            return RecallAndCountAsync(recalls, reason, cancellationToken);
        }

        /// <inheritdoc />
        public bool HoldsDelegations => Enabled && _StateManager.HasDelegations();

        /// <inheritdoc />
        public Task<int> RecallForOtherListenerAsync(NfsFileHandleTarget target, bool writeDelegationsOnly, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enabled || !_StateManager.HasDelegations())
            {
                return Task.FromResult(0);
            }

            string fileKey = NfsStateFileKeys.Create(target, _Server.Settings.UsesOpaqueIdentity);
            IReadOnlyList<Nfs40DelegationRecallInfo> recalls = _StateManager.RequestExternalRecalls(fileKey, writeDelegationsOnly);
            return RecallAndCountAsync(recalls, reason, cancellationToken);
        }

        /// <inheritdoc />
        public bool ConflictsWithGrant(NfsFileHandleTarget target, NfsDelegationKind kind)
        {
            ArgumentNullException.ThrowIfNull(target);
            return Enabled && _StateManager.ConflictsWithForeignGrant(NfsStateFileKeys.Create(target, _Server.Settings.UsesOpaqueIdentity), kind);
        }

        /// <inheritdoc />
        public async Task ProcessRemoteRecallRequestsAsync(CancellationToken cancellationToken)
        {
            if (!Enabled)
            {
                return;
            }

            IReadOnlyList<Nfs40DelegationRecallInfo> recalls = await _StateManager.FlushStoreAsync(cancellationToken).ConfigureAwait(false);
            await StartRecallsAsync(recalls, NfsDelegationRecallReason.RemoteConflict, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Notifies the host of the recalls (when it registered <see cref="Server.Abstractions.Capabilities.INfsDelegations"/>)
        /// and schedules the CB_RECALL calls.
        /// </summary>
        /// <param name="recalls">The delegations being recalled.</param>
        /// <param name="reason">Why.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the host is notified.</returns>
        internal async Task StartRecallsAsync(IReadOnlyList<Nfs40DelegationRecallInfo> recalls, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            if (recalls.Count == 0)
            {
                return;
            }

            if (_Server.Capabilities.Delegations is not null)
            {
                for (int index = 0; index < recalls.Count; index++)
                {
                    Nfs40DelegationRecallInfo recall = recalls[index];
                    if (string.IsNullOrWhiteSpace(recall.ExportPath) || string.IsNullOrWhiteSpace(recall.SourcePath))
                    {
                        continue;
                    }

                    await _Server.Capabilities.TrackedDelegations!.RecallDelegationAsync(
                        new NfsRecallDelegationRequest(
                            recall.ExportPath,
                            recall.SourcePath,
                            recall.ClientId,
                            recall.DelegationKind,
                            recall.StateId.other ?? Array.Empty<byte>(),
                            reason,
                            cancellationToken)).ConfigureAwait(false);
                }
            }

            RequestRun();
        }

        /// <summary>
        /// Schedules a pass of the service soon (after SETCLIENTID_CONFIRM, or when a recall is needed).
        /// </summary>
        internal void RequestRun()
        {
            if (!Enabled)
            {
                return;
            }

            Interlocked.Exchange(ref _RunRequested, 1);
            if (Interlocked.CompareExchange(ref _Running, 1, 0) == 0)
            {
                _ = RunLoopAsync();
            }
        }

        /// <summary>
        /// Probes the callback path of a client that was just confirmed, waiting at most
        /// <see cref="ConfirmProbeWait"/> for the CB_NULL reply; a longer probe completes in the background.
        /// </summary>
        /// <param name="clientId">The confirmed client.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the probe finished or the wait ended.</returns>
        internal async Task ProbeConfirmedClientAsync(ulong clientId, CancellationToken cancellationToken)
        {
            if (!Enabled)
            {
                return;
            }

            Task probe = ProbeInBackgroundAsync(clientId);
            Task finished = await Task.WhenAny(probe, Task.Delay(ConfirmProbeWait, cancellationToken)).ConfigureAwait(false);
            if (!ReferenceEquals(finished, probe))
            {
                RequestRun();
            }
        }

        /// <inheritdoc />
        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            if (!Enabled)
            {
                return;
            }

            await RunPassAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Asks the holder of a write delegation for the file's size and change attributes with CB_GETATTR (RFC 7530
        /// Section 10.4.3). Returns null when the client did not answer, in which case the caller recalls the delegation.
        /// </summary>
        /// <param name="delegation">The write delegation.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The attributes, or null.</returns>
        internal async Task<Nfs40CallbackAttributes?> GetAttributesAsync(Nfs40WriteDelegationSnapshot delegation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(delegation);
            if (!_Settings.UseCallbackGetAttributes)
            {
                return null;
            }

            Nfs40CallbackClient? client = GetClient(delegation.ClientId);
            if (client is null)
            {
                return null;
            }

            nfs_cb_argop4 operation = new nfs_cb_argop4
            {
                argop = (uint)nfs_cb_opnum4.OP_CB_GETATTR,
                opcbgetattr = new CB_GETATTR4args
                {
                    fh = new nfs_fh4 { Value = Nfs40StateManager.CloneBytes(delegation.FileHandle) },
                    attr_request = Nfs40CallbackAttributes.CreateRequest(),
                },
            };
            CB_COMPOUND4res? result = await client.CompoundAsync(new[] { operation }, _Settings.CallbackTimeout, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                _StateManager.SetCallbackState(client.Target.ClientId, client.Target.Epoch, Nfs40CallbackState.Down);
                return null;
            }

            if (result.status != nfsstat4.NFS4_OK
                || result.resarray is not { Length: 1 } results
                || results[0].opcbgetattr?.resok4?.obj_attributes is not fattr4 attributes)
            {
                return null;
            }

            return Nfs40CallbackAttributes.TryRead(attributes);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            List<Nfs40CallbackClient> clients;
            lock (_SyncRoot)
            {
                _Disposed = true;
                clients = new List<Nfs40CallbackClient>(_Clients.Values);
                _Clients.Clear();
            }

            _Timer?.Dispose();
            for (int index = 0; index < clients.Count; index++)
            {
                clients[index].Dispose();
            }
        }

        private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

        private static void OnTick(WeakReference<Nfs40DelegationService> weak)
        {
            if (weak.TryGetTarget(out Nfs40DelegationService? service))
            {
                service.RequestRun();
            }
        }

        private async Task<int> RecallAndCountAsync(IReadOnlyList<Nfs40DelegationRecallInfo> recalls, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            await StartRecallsAsync(recalls, reason, cancellationToken).ConfigureAwait(false);
            return recalls.Count;
        }

        private async Task RunLoopAsync()
        {
            try
            {
                while (Interlocked.Exchange(ref _RunRequested, 0) == 1)
                {
                    try
                    {
                        await RunPassAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        // A failing host or store must not stop recalls; the next tick retries.
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _Running, 0);
                if (Volatile.Read(ref _RunRequested) == 1)
                {
                    RequestRun();
                }
            }
        }

        private async Task RunPassAsync(CancellationToken cancellationToken)
        {
            lock (_SyncRoot)
            {
                if (_Disposed)
                {
                    return;
                }
            }

            // Delegation timers run on behalf of no caller.
            using NfsCallerContextScopeHandle suppressed = NfsCallerContextScope.Suppress();
            await ProbeClientsAsync(cancellationToken).ConfigureAwait(false);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now - _LastRemotePollUtc >= _Settings.RemoteRecallPollInterval)
            {
                _LastRemotePollUtc = now;
                if (_StateManager.HasDelegations())
                {
                    await ProcessRemoteRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            IReadOnlyList<Nfs40DelegationRecallInfo> due = _StateManager.TakeDueRecalls(_Settings.RecallRetryInterval);
            if (due.Count > 0)
            {
                Task[] sends = new Task[due.Count];
                for (int index = 0; index < due.Count; index++)
                {
                    sends[index] = SendRecallAsync(due[index], cancellationToken);
                }

                await Task.WhenAll(sends).ConfigureAwait(false);
            }

            // RFC 7530 10.4.6: a delegation not returned within the recall timeout (at least one lease) is revoked, so
            // the conflicting operation can proceed.
            _StateManager.RevokeOverdueRecalls();
        }

        private async Task ProbeInBackgroundAsync(ulong clientId)
        {
            try
            {
                using NfsCallerContextScopeHandle suppressed = NfsCallerContextScope.Suppress();
                await ProbeAsync(clientId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // The periodic pass probes again.
            }
        }

        private async Task ProbeClientsAsync(CancellationToken cancellationToken)
        {
            PruneClients();
            IReadOnlyList<ulong> clientIds = _StateManager.GetUnprobedClients();
            List<Task> probes = new List<Task>(clientIds.Count);
            for (int index = 0; index < clientIds.Count; index++)
            {
                probes.Add(ProbeAsync(clientIds[index], cancellationToken));
            }

            await Task.WhenAll(probes).ConfigureAwait(false);
        }

        private async Task ProbeAsync(ulong clientId, CancellationToken cancellationToken)
        {
            Nfs40CallbackClient? client = GetClient(clientId);
            if (client is null)
            {
                return;
            }

            Nfs40CallbackTarget? current = _StateManager.GetCallbackTarget(clientId);
            lock (_SyncRoot)
            {
                // RFC 7530 10.4.5: a down path is probed again from time to time, not on every pass.
                if (current is null
                    || (current.State == Nfs40CallbackState.Down
                        && _LastProbeUtc.TryGetValue(clientId, out DateTimeOffset last)
                        && DateTimeOffset.UtcNow - last < _Settings.RecallRetryInterval))
                {
                    return;
                }

                _LastProbeUtc[clientId] = DateTimeOffset.UtcNow;
            }

            Nfs40CallbackState state;
            if (client.Target.RequiresGss || client.Target.Program == 0U)
            {
                // No usable callback: RPCSEC_GSS callbacks are not supported, and program 0 with no address is how a
                // client says it accepts no callbacks.
                state = Nfs40CallbackState.Down;
            }
            else
            {
                bool answered = await client.ProbeAsync(_Settings.CallbackTimeout, cancellationToken).ConfigureAwait(false);
                state = answered ? Nfs40CallbackState.Up : Nfs40CallbackState.Down;
            }

            _StateManager.SetCallbackState(client.Target.ClientId, client.Target.Epoch, state);
        }

        private async Task SendRecallAsync(Nfs40DelegationRecallInfo recall, CancellationToken cancellationToken)
        {
            bool acknowledged = false;
            try
            {
                Nfs40CallbackClient? client = GetClient(recall.ClientId);
                if (client is null)
                {
                    return;
                }

                nfs_cb_argop4 operation = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_RECALL,
                    opcbrecall = new CB_RECALL4args
                    {
                        stateid = recall.StateId,
                        truncate = false,
                        fh = new nfs_fh4 { Value = Nfs40StateManager.CloneBytes(recall.FileHandle) },
                    },
                };
                CB_COMPOUND4res? result = await client.CompoundAsync(new[] { operation }, _Settings.CallbackTimeout, cancellationToken).ConfigureAwait(false);
                if (result is null)
                {
                    // RFC 7530 10.4.6: the recall failed, so the path is down; the recall is retried and the delegation is
                    // revoked when the recall timeout passes.
                    _StateManager.SetCallbackState(client.Target.ClientId, client.Target.Epoch, Nfs40CallbackState.Down);
                    return;
                }

                _StateManager.SetCallbackState(client.Target.ClientId, client.Target.Epoch, Nfs40CallbackState.Up);

                // RFC 7530 18.2.5: NFS4_OK means the client will return the delegation. NFS4ERR_BADHANDLE or
                // NFS4ERR_BAD_STATEID can mean the client has not yet seen the OPEN reply that granted it (RFC 7530 10.4.5),
                // so the recall is sent again later.
                acknowledged = result.status == nfsstat4.NFS4_OK;
            }
            finally
            {
                _StateManager.CompleteRecallAttempt(recall.TokenKey, acknowledged);
            }
        }

        private void PruneClients()
        {
            List<Nfs40CallbackClient>? removed = null;
            lock (_SyncRoot)
            {
                foreach (KeyValuePair<ulong, Nfs40CallbackClient> entry in _Clients)
                {
                    if (_StateManager.GetCallbackTarget(entry.Key) is null)
                    {
                        removed ??= new List<Nfs40CallbackClient>();
                        removed.Add(entry.Value);
                    }
                }

                if (removed is not null)
                {
                    for (int index = 0; index < removed.Count; index++)
                    {
                        _Clients.Remove(removed[index].Target.ClientId);
                        _LastProbeUtc.Remove(removed[index].Target.ClientId);
                    }
                }
            }

            if (removed is not null)
            {
                for (int index = 0; index < removed.Count; index++)
                {
                    removed[index].Dispose();
                }
            }
        }

        private Nfs40CallbackClient? GetClient(ulong clientId)
        {
            Nfs40CallbackTarget? target = _StateManager.GetCallbackTarget(clientId);
            if (target is null)
            {
                return null;
            }

            Nfs40CallbackClient? stale = null;
            Nfs40CallbackClient client;
            lock (_SyncRoot)
            {
                if (_Disposed)
                {
                    return null;
                }

                if (_Clients.TryGetValue(clientId, out Nfs40CallbackClient? existing) && existing.Target.Epoch == target.Epoch)
                {
                    client = existing;
                }
                else
                {
                    stale = existing;
                    client = new Nfs40CallbackClient(target);
                    _Clients[clientId] = client;
                }
            }

            stale?.Dispose();
            return client;
        }
    }
}
