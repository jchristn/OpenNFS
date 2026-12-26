namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal.Delegations;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;

    /// <summary>
    /// Runs the server side of NFSv4.1 and NFSv4.2 delegations (RFC 8881 Sections 10.2 to 10.4 and 20): probes each
    /// session's backchannel, sends CB_RECALL, CB_GETATTR, and CB_RECALL_ANY in CB_COMPOUNDs that start with CB_SEQUENCE
    /// on backchannel slot 0, retries recalls, revokes delegations not returned within the recall timeout, and reads the
    /// recall requests other instances leave in the state store. Thread safe.
    /// </summary>
    internal sealed class Nfs41DelegationService : INfsDelegationListener, IDisposable
    {
        private const uint CallbackVersion = 1U;
        private const uint ProcedureNull = 0U;
        private const uint ProcedureCompound = 1U;
        private static readonly TimeSpan _MinimumTick = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan _AttributeWait = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan _AttributeFreshness = TimeSpan.FromSeconds(2);

        private readonly OpenNfsServer _Server;
        private readonly Nfs41StateManager _State;
        private readonly NfsDelegationSettings _Settings;
        private readonly ConcurrentDictionary<string, RpcServerConnectionChannel> _Channels = new ConcurrentDictionary<string, RpcServerConnectionChannel>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, DateTimeOffset> _LastProbeUtc = new ConcurrentDictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        private readonly Timer? _Timer;
        private DateTimeOffset _LastRemotePollUtc = DateTimeOffset.MinValue;
        private int _Running;
        private int _RunRequested;
        private int _Disposed;

        internal Nfs41DelegationService(OpenNfsServer server, Nfs41StateManager state)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(state);
            _Server = server;
            _State = state;
            _Settings = server.Settings.Delegations;
            _State.DelegationSettings = _Settings;
            Enabled = server.Settings.DelegationsEnabled;
            if (!Enabled)
            {
                return;
            }

            server.DelegationListeners.Register(this);
            TimeSpan tick = _Settings.RecallRetryInterval < _Settings.RemoteRecallPollInterval ? _Settings.RecallRetryInterval : _Settings.RemoteRecallPollInterval;
            tick = tick < TimeSpan.FromSeconds(1) ? tick : TimeSpan.FromSeconds(1);
            tick = tick < _MinimumTick ? _MinimumTick : tick;
            WeakReference<Nfs41DelegationService> weak = new WeakReference<Nfs41DelegationService>(this);
            _Timer = new Timer(static state => OnTick((WeakReference<Nfs41DelegationService>)state!), weak, tick, tick);
        }

        /// <summary>
        /// Gets a value indicating whether this listener grants delegations.
        /// </summary>
        internal bool Enabled { get; }

        /// <summary>
        /// Remembers the RPC channel of a connection, so callbacks can be sent on it once it is bound to a backchannel.
        /// </summary>
        internal void RegisterChannel(string connectionId, RpcServerConnectionChannel channel)
        {
            if (Enabled)
            {
                _Channels[connectionId] = channel;
            }
        }

        /// <summary>
        /// Forgets a closed connection.
        /// </summary>
        internal void ConnectionClosed(string connectionId)
        {
            _Channels.TryRemove(connectionId, out _);
        }

        /// <inheritdoc />
        public Task<int> RecallForExternalChangeAsync(NfsFileHandleTarget target, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (!Enabled)
            {
                return Task.FromResult(0);
            }

            IReadOnlyList<Nfs41DelegationStateRecord> recalls = _State.CollectConflicts(0UL, BuildFileKey(target), reason == NfsDelegationRecallReason.Read);
            return StartAndCountAsync(recalls, reason, cancellationToken);
        }

        /// <inheritdoc />
        public bool HoldsDelegations => Enabled && _State.HasDelegations();

        /// <inheritdoc />
        public Task<int> RecallForOtherListenerAsync(NfsFileHandleTarget target, bool writeDelegationsOnly, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (!Enabled || !_State.HasDelegations())
            {
                return Task.FromResult(0);
            }

            IReadOnlyList<Nfs41DelegationStateRecord> recalls = _State.CollectConflicts(0UL, BuildFileKey(target), writeDelegationsOnly);
            return StartAndCountAsync(recalls, reason, cancellationToken);
        }

        /// <inheritdoc />
        public bool ConflictsWithGrant(NfsFileHandleTarget target, NfsDelegationKind kind)
        {
            ArgumentNullException.ThrowIfNull(target);
            return Enabled && _State.ConflictsWithForeignGrant(BuildFileKey(target), kind);
        }

        /// <inheritdoc />
        public async Task ProcessRemoteRecallRequestsAsync(CancellationToken cancellationToken)
        {
            if (!Enabled)
            {
                return;
            }

            IReadOnlyList<Nfs41DelegationStateRecord> recalls = await _State.CollectRemoteRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
            await StartRecallsAsync(recalls, NfsDelegationRecallReason.RemoteConflict, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Recalls the delegations of other clients an operation conflicts with and, when the requester is unknown (a
        /// special stateid), those of other instances through the state store. Returns true when the operation must wait
        /// (NFS4ERR_DELAY, RFC 8881 Section 10.4.4).
        /// </summary>
        internal async Task<bool> RecallConflictsAsync(
            ulong requester,
            Nfs41ResolvedHandle file,
            bool readOnly,
            bool includeRemote,
            NfsDelegationRecallReason reason,
            CancellationToken cancellationToken)
        {
            if (!Enabled || file.PathInfo.Kind != NfsPathKind.File)
            {
                return false;
            }

            IReadOnlyList<Nfs41DelegationStateRecord> recalls = _State.CollectConflicts(requester, file.FileKey, readOnly);
            bool outstanding = recalls.Count > 0;
            if (outstanding)
            {
                await StartRecallsAsync(recalls, reason, cancellationToken).ConfigureAwait(false);
            }

            // Every client of another listener of this server is another client here.
            outstanding |= await _Server.RecallOtherListenersAsync(this, file.Target, readOnly, reason, cancellationToken).ConfigureAwait(false) > 0;

            if (includeRemote)
            {
                IReadOnlyList<NfsStateDelegation> remote = await _State.Store.Store.RequestDelegationRecallAsync(
                    file.StoreFileKey,
                    _State.Store.InstanceId,
                    readOnly ? NfsStateIoKind.Read : NfsStateIoKind.Write,
                    DateTimeOffset.UtcNow,
                    cancellationToken).ConfigureAwait(false);
                outstanding |= remote.Count > 0;
            }

            return outstanding;
        }

        /// <summary>
        /// Notifies the host of the recalls and schedules CB_RECALL for each.
        /// </summary>
        internal async Task StartRecallsAsync(IReadOnlyList<Nfs41DelegationStateRecord> recalls, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            if (recalls.Count == 0)
            {
                return;
            }

            if (_Server.Capabilities.Delegations is not null)
            {
                for (int index = 0; index < recalls.Count; index++)
                {
                    Nfs41DelegationStateRecord recall = recalls[index];
                    await _Server.Capabilities.TrackedDelegations!.RecallDelegationAsync(
                        new NfsRecallDelegationRequest(
                            recall.Handle.Target.ExportPath,
                            recall.Handle.Target.SourcePath,
                            recall.Client.ClientId,
                            recall.DelegationKind,
                            recall.Other,
                            reason,
                            cancellationToken)).ConfigureAwait(false);
                }
            }

            RequestRun();
        }

        /// <summary>
        /// Schedules a pass soon (a new backchannel, or a recall to send).
        /// </summary>
        internal void RequestRun()
        {
            if (!Enabled || Volatile.Read(ref _Disposed) == 1)
            {
                return;
            }

            Interlocked.Exchange(ref _RunRequested, 1);
            if (Interlocked.CompareExchange(ref _Running, 1, 0) == 0)
            {
                _ = RunLoopAsync();
            }
        }

        /// <inheritdoc />
        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            if (Enabled)
            {
                await RunPassAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// GETATTR of size or change for a file another client holds a write delegation for (RFC 8881 Sections 10.4.3 and
        /// 18.7.4). Sends CB_GETATTR and waits briefly; returns the handle to encode (with the client's size and change
        /// when the file is modified there), or null when GETATTR must answer NFS4ERR_DELAY.
        /// </summary>
        internal async Task<Nfs41ResolvedHandle?> ApplyWriteDelegationAttributesAsync(
            ulong requester,
            Nfs41ResolvedHandle handle,
            bitmap4? request,
            CancellationToken cancellationToken)
        {
            if (!Enabled || handle.PathInfo.Kind != NfsPathKind.File || !RequestsSizeOrChange(request))
            {
                return handle;
            }

            // A write delegation held through another listener of this server is recalled rather than queried (RFC 8881
            // 10.4.3 lets the server recall instead of sending CB_GETATTR); the GETATTR waits for it.
            if (await _Server.RecallOtherListenersAsync(this, handle.Target, true, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false) > 0)
            {
                return null;
            }

            Nfs41DelegationStateRecord? delegation = _State.FindForeignWriteDelegation(requester, handle.FileKey);
            if (delegation is null)
            {
                return handle;
            }

            if (delegation.RecallRequested)
            {
                return null;
            }

            if (!_State.HasFreshCallbackAttributes(delegation, _AttributeFreshness) || !_Settings.UseCallbackGetAttributes)
            {
                Task<bool> query = _Settings.UseCallbackGetAttributes && _State.TryBeginCallbackAttributes(delegation)
                    ? QueryAttributesAsync(delegation)
                    : Task.FromResult(false);
                Task finished = await Task.WhenAny(query, Task.Delay(_AttributeWait, cancellationToken)).ConfigureAwait(false);
                if (!ReferenceEquals(finished, query))
                {
                    return null;
                }

                if (!await query.ConfigureAwait(false))
                {
                    // RFC 8881 10.4.3: the server may recall instead; GETATTR waits for the return or revocation.
                    await StartRecallsAsync(_State.CollectConflicts(requester, handle.FileKey, true), NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false);
                    return null;
                }
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            ulong serverChange = Math.Max(Nfs41AttributeEncoder.CreateChangeId(handle.PathInfo), unchecked((ulong)now.UtcTicks));
            if (!_State.TryGetModifiedAttributes(delegation, handle.PathInfo.Length, serverChange, _AttributeFreshness, out ulong size, out ulong change))
            {
                return handle;
            }

            // RFC 8881 10.4.3: report the client's size, nsc as change, and the current time as time_modify and
            // time_metadata. The encoder derives change from the change time and the size, so the change time is chosen
            // to make it come out as nsc.
            NfsPathInfo info = handle.PathInfo;
            long changeTicks = unchecked((long)(change ^ size));
            DateTimeOffset changeTime = changeTicks > 0L && changeTicks <= DateTimeOffset.MaxValue.UtcTicks ? new DateTimeOffset(changeTicks, TimeSpan.Zero) : now;
            return handle.WithPathInfo(new NfsPathInfo(info.Path, info.Kind, size, info.AccessTimeUtc, now, changeTime, info.Mode, info.Identity)
            {
                LinkCount = info.LinkCount,
                Uid = info.Uid,
                Gid = info.Gid,
                FileId = info.FileId,
                SpecialFileKind = info.SpecialFileKind,
            });
        }

        /// <summary>
        /// Asks clients to return delegations when the server is at its limit (CB_RECALL_ANY, RFC 8881 Section 20.6): the
        /// client keeps at most half of the delegations it holds.
        /// </summary>
        internal void RequestRecallAny(Nfs41ClientRecord client)
        {
            if (!Enabled)
            {
                return;
            }

            _ = SendRecallAnyAsync(client);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Interlocked.Exchange(ref _Disposed, 1);
            _Timer?.Dispose();
        }

        private static bool RequestsSizeOrChange(bitmap4? request)
        {
            uint[] words = request?.Value ?? Array.Empty<uint>();
            uint mask = (1U << (int)Nfs41Constants.FATTR4_CHANGE) | (1U << (int)Nfs41Constants.FATTR4_SIZE);
            return words.Length > 0 && (words[0] & mask) != 0U;
        }

        private static void OnTick(WeakReference<Nfs41DelegationService> weak)
        {
            if (weak.TryGetTarget(out Nfs41DelegationService? service))
            {
                service.RequestRun();
            }
        }

        private static opaque_auth CreateCredential(Nfs41SessionRecord session)
        {
            // RFC 8881 18.36.3: the callback uses one of the security parameters the client gave; AUTH_SYS when offered.
            callback_sec_parms4[] parameters = session.CallbackSecurity;
            for (int index = 0; index < parameters.Length; index++)
            {
                if (parameters[index].cb_secflavor == 1U && parameters[index].cbsp_sys_cred is authsys_parms system)
                {
                    return RpcAuthenticationCodec.CreateSystem(system);
                }
            }

            return RpcAuthenticationCodec.CreateNone();
        }

        private string BuildFileKey(NfsFileHandleTarget target)
        {
            return _Server.Settings.UsesOpaqueIdentity
                ? NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(target, null))
                : target.ExportPath + "\n" + target.SourcePath;
        }

        private async Task<int> StartAndCountAsync(IReadOnlyList<Nfs41DelegationStateRecord> recalls, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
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
            if (Volatile.Read(ref _Disposed) == 1)
            {
                return;
            }

            using NfsCallerContextScopeHandle suppressed = NfsCallerContextScope.Suppress();
            IReadOnlyList<Nfs41SessionRecord> unprobed = _State.GetUnprobedBackchannels();
            if (unprobed.Count > 0)
            {
                Task[] probes = new Task[unprobed.Count];
                for (int index = 0; index < unprobed.Count; index++)
                {
                    probes[index] = ProbeAsync(unprobed[index], cancellationToken);
                }

                await Task.WhenAll(probes).ConfigureAwait(false);
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now - _LastRemotePollUtc >= _Settings.RemoteRecallPollInterval)
            {
                _LastRemotePollUtc = now;
                await ProcessRemoteRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<Nfs41DelegationStateRecord> due = _State.TakeDueRecalls(_Settings.RecallRetryInterval);
            if (due.Count > 0)
            {
                Task[] sends = new Task[due.Count];
                for (int index = 0; index < due.Count; index++)
                {
                    sends[index] = SendRecallAsync(due[index], cancellationToken);
                }

                await Task.WhenAll(sends).ConfigureAwait(false);
            }

            // RFC 8881 10.4.5 and 10.2.1: a recalled delegation not returned within the recall timeout (one lease at least)
            // is revoked; SEQUENCE then reports SEQ4_STATUS_RECALLABLE_STATE_REVOKED.
            _State.RevokeOverdueRecalls();
        }

        private async Task ProbeAsync(Nfs41SessionRecord session, CancellationToken cancellationToken)
        {
            if (session.BackchannelState == Nfs41BackchannelState.Down
                && _LastProbeUtc.TryGetValue(session.Key, out DateTimeOffset last)
                && DateTimeOffset.UtcNow - last < _Settings.RecallRetryInterval)
            {
                return;
            }

            _LastProbeUtc[session.Key] = DateTimeOffset.UtcNow;
            if (!session.CallbackSecurityUsable)
            {
                _State.SetBackchannelState(session, Nfs41BackchannelState.Down);
                return;
            }

            bool answered = false;
            foreach (Nfs41BackchannelRoute route in _State.GetBackchannelRoutes(session.Client))
            {
                if (!ReferenceEquals(route.Session, session) || !_Channels.TryGetValue(route.ConnectionId, out RpcServerConnectionChannel? channel) || !channel.IsOpen)
                {
                    continue;
                }

                try
                {
                    // RFC 8881 2.10.3.1 and 18.36.3: CB_NULL on the backchannel shows the client services callbacks there.
                    RpcMessageEnvelope reply = await channel.CallAsync(
                        session.CallbackProgram,
                        CallbackVersion,
                        ProcedureNull,
                        CreateCredential(session),
                        ReadOnlyMemory<byte>.Empty,
                        _Settings.CallbackTimeout,
                        cancellationToken).ConfigureAwait(false);
                    answered = NfsCallbackCredentials.IsSuccess(reply);
                }
                catch (Exception exception) when (exception is IOException || exception is TimeoutException || exception is ObjectDisposedException || exception is XdrDataException || exception is InvalidDataException)
                {
                    answered = false;
                }

                if (answered)
                {
                    break;
                }
            }

            _State.SetBackchannelState(session, answered ? Nfs41BackchannelState.Up : Nfs41BackchannelState.Down);
        }

        private async Task SendRecallAsync(Nfs41DelegationStateRecord delegation, CancellationToken cancellationToken)
        {
            bool acknowledged = false;
            try
            {
                nfs_cb_argop4 operation = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_RECALL,
                    opcbrecall = new CB_RECALL4args
                    {
                        stateid = delegation.ToStateId(),
                        truncate = false,
                        fh = new nfs_fh4 { Value = delegation.FileHandleBytes },
                    },
                };
                CB_COMPOUND4res? result = await CallCompoundAsync(delegation.Client, operation, cancellationToken).ConfigureAwait(false);

                // RFC 8881 20.2.3: NFS4_OK means the client will return the delegation. Any other answer, or none, leaves
                // the recall to be retried until it is returned or revoked.
                acknowledged = result is not null
                    && result.status == nfsstat4.NFS4_OK;
            }
            finally
            {
                _State.CompleteRecallAttempt(delegation, acknowledged);
            }
        }

        private async Task<bool> QueryAttributesAsync(Nfs41DelegationStateRecord delegation)
        {
            bool answered = false;
            ulong? change = null;
            ulong? size = null;
            try
            {
                using NfsCallerContextScopeHandle suppressed = NfsCallerContextScope.Suppress();
                nfs_cb_argop4 operation = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_GETATTR,
                    opcbgetattr = new CB_GETATTR4args
                    {
                        fh = new nfs_fh4 { Value = delegation.FileHandleBytes },
                        attr_request = new bitmap4 { Value = new[] { (1U << (int)Nfs41Constants.FATTR4_CHANGE) | (1U << (int)Nfs41Constants.FATTR4_SIZE) } },
                    },
                };
                CB_COMPOUND4res? result = await CallCompoundAsync(delegation.Client, operation, CancellationToken.None).ConfigureAwait(false);
                if (result?.status == nfsstat4.NFS4_OK
                    && result.resarray is { Length: 2 } results
                    && results[1].opcbgetattr?.resok4?.obj_attributes is fattr4 attributes)
                {
                    answered = TryReadAttributes(attributes, out change, out size);
                }
            }
            finally
            {
                _State.CompleteCallbackAttributes(delegation, change, size, answered);
            }

            return answered;
        }

        private static bool TryReadAttributes(fattr4 attributes, out ulong? change, out ulong? size)
        {
            change = null;
            size = null;
            uint[] mask = attributes.attrmask?.Value ?? Array.Empty<uint>();
            uint word0 = mask.Length > 0 ? mask[0] : 0U;
            uint changeBit = 1U << (int)Nfs41Constants.FATTR4_CHANGE;
            uint sizeBit = 1U << (int)Nfs41Constants.FATTR4_SIZE;
            for (int index = 1; index < mask.Length; index++)
            {
                if (mask[index] != 0U)
                {
                    return false;
                }
            }

            if ((word0 & ~(changeBit | sizeBit)) != 0U)
            {
                return false;
            }

            try
            {
                XdrReader reader = new XdrReader(attributes.attr_vals?.Value ?? Array.Empty<byte>());
                change = (word0 & changeBit) != 0U ? reader.ReadUInt64() : null;
                size = (word0 & sizeBit) != 0U ? reader.ReadUInt64() : null;
                return true;
            }
            catch (XdrDataException)
            {
                return false;
            }
        }

        private async Task SendRecallAnyAsync(Nfs41ClientRecord client)
        {
            try
            {
                using NfsCallerContextScopeHandle suppressed = NfsCallerContextScope.Suppress();
                int held = _State.GetClientDelegations(client).Count;
                nfs_cb_argop4 operation = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_RECALL_ANY,
                    opcbrecall_any = new CB_RECALL_ANY4args
                    {
                        craa_objects_to_keep = (uint)(held / 2),
                        craa_type_mask = new bitmap4 { Value = new[] { (1U << (int)Nfs41Constants.RCA4_TYPE_MASK_RDATA_DLG) | (1U << (int)Nfs41Constants.RCA4_TYPE_MASK_WDATA_DLG) } },
                    },
                };
                _ = await CallCompoundAsync(client, operation, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // CB_RECALL_ANY is advisory (RFC 8881 20.6.3); a failure changes nothing.
            }
        }

        /// <summary>
        /// Sends CB_COMPOUND { CB_SEQUENCE, operation } on a backchannel of the client (RFC 8881 Sections 20.9 and 2.10.6),
        /// using slot 0. Returns null when no backchannel answered.
        /// </summary>
        private async Task<CB_COMPOUND4res?> CallCompoundAsync(Nfs41ClientRecord client, nfs_cb_argop4 operation, CancellationToken cancellationToken)
        {
            IReadOnlyList<Nfs41BackchannelRoute> routes = _State.GetBackchannelRoutes(client);
            for (int index = 0; index < routes.Count; index++)
            {
                Nfs41BackchannelRoute route = routes[index];
                if (!_Channels.TryGetValue(route.ConnectionId, out RpcServerConnectionChannel? channel) || !channel.IsOpen || !route.Session.CallbackSecurityUsable)
                {
                    continue;
                }

                CB_COMPOUND4res? result = await CallOnSessionAsync(route.Session, channel, operation, cancellationToken).ConfigureAwait(false);
                if (result is not null)
                {
                    _State.SetBackchannelState(route.Session, Nfs41BackchannelState.Up);
                    return result;
                }

                _State.SetBackchannelState(route.Session, Nfs41BackchannelState.Down);
            }

            return null;
        }

        private async Task<CB_COMPOUND4res?> CallOnSessionAsync(Nfs41SessionRecord session, RpcServerConnectionChannel channel, nfs_cb_argop4 operation, CancellationToken cancellationToken)
        {
            await session.BackchannelGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    uint sequence = session.BackchannelSequence == uint.MaxValue ? 1U : session.BackchannelSequence + 1U;
                    CB_COMPOUND4args arguments = new CB_COMPOUND4args
                    {
                        tag = new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } },
                        minorversion = session.MinorVersion,
                        callback_ident = 0U,
                        argarray = new[]
                        {
                            new nfs_cb_argop4
                            {
                                argop = (uint)nfs_cb_opnum4.OP_CB_SEQUENCE,
                                opcbsequence = new CB_SEQUENCE4args
                                {
                                    csa_sessionid = new sessionid4 { Value = (byte[])session.SessionId.Clone() },
                                    csa_sequenceid = new sequenceid4 { Value = sequence },
                                    csa_slotid = new slotid4 { Value = 0U },
                                    csa_highest_slotid = new slotid4 { Value = 0U },
                                    csa_cachethis = false,
                                    csa_referring_call_lists = Array.Empty<referring_call_list4>(),
                                },
                            },
                            operation,
                        },
                    };
                    XdrWriter writer = new XdrWriter();
                    arguments.WriteTo(writer);
                    RpcMessageEnvelope reply;
                    try
                    {
                        reply = await channel.CallAsync(
                            session.CallbackProgram,
                            CallbackVersion,
                            ProcedureCompound,
                            CreateCredential(session),
                            writer.ToArray(),
                            _Settings.CallbackTimeout,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException || exception is TimeoutException || exception is ObjectDisposedException)
                    {
                        // No reply: the slot keeps its sequenceid, so a retry is seen as a retransmission (RFC 8881 2.10.6.1).
                        return null;
                    }

                    if (!NfsCallbackCredentials.IsSuccess(reply))
                    {
                        return null;
                    }

                    CB_COMPOUND4res result;
                    try
                    {
                        result = CB_COMPOUND4res.ReadFrom(new XdrReader(reply.ProcedurePayload));
                    }
                    catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
                    {
                        return null;
                    }

                    nfsstat4? sequenceStatus = result.resarray is { Length: > 0 } results ? results[0].opcbsequence?.csr_status : result.status;
                    if (sequenceStatus == nfsstat4.NFS4ERR_SEQ_MISORDERED && attempt == 0)
                    {
                        // The client's slot disagrees (a restarted backchannel): start the slot over at sequenceid 1.
                        session.BackchannelSequence = 0U;
                        continue;
                    }

                    if (sequenceStatus == nfsstat4.NFS4_OK)
                    {
                        session.BackchannelSequence = sequence;
                    }

                    return result;
                }

                return null;
            }
            finally
            {
                session.BackchannelGate.Release();
            }
        }
    }
}
