namespace OpenNFS.Protocol.V3.Nlm
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Nlm.Callbacks;
    using OpenNFS.Protocol.V3.Nlm.LockAdapters;
    using OpenNFS.Protocol.V3.Nsm;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Protocol.V3.Telemetry;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.HostStatus;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    internal sealed class NlmV4Service
    {
        private readonly INlmV4GrantedCallbackDispatcher _grantedCallbackDispatcher;
        private readonly List<PendingBlockedLock> _pendingBlockedLocks;
        private readonly NsmRecoveryCoordinator _recoveryCoordinator;
        private readonly OpenNfsServer _server;
        private readonly NlmV4ShareSupport _shares;
        private readonly NlmV4HeldLockRegistry _heldLocks;
        private readonly NlmClientMonitor _clientMonitor;
        private readonly object _syncRoot;

        internal NlmV4Service(
            OpenNfsServer server,
            INlmV4GrantedCallbackDispatcher? grantedCallbackDispatcher = null,
            NsmRecoveryCoordinator? recoveryCoordinator = null)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
            _grantedCallbackDispatcher = new TelemetryNlmV4GrantedCallbackDispatcher(grantedCallbackDispatcher ?? NoOpNlmV4GrantedCallbackDispatcher.Instance);
            _recoveryCoordinator = recoveryCoordinator ?? new NsmRecoveryCoordinator();
            _pendingBlockedLocks = new List<PendingBlockedLock>();
            _shares = new NlmV4ShareSupport(server);
            _heldLocks = new NlmV4HeldLockRegistry();
            _clientMonitor = new NlmClientMonitor(server);
            _syncRoot = new object();
        }

        internal async Task<RpcMessageEnvelope> DispatchAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            rpc_msg_body? body = request.Header.body;
            if (body?.mtype != msg_type.CALL || body.cbody is null)
            {
                throw new ArgumentException("The NLM v4 service requires an ONC RPC call envelope.", nameof(request));
            }

            using NfsCallerContextScopeHandle callerScope = NfsCallerContextScope.Enter(
                NfsCallerContextFactory.Create(request, authenticatedCall: null, protocolVersion: 3, minorVersion: 0, cancellationToken));

            using HostStatusScope hostStatus = HostStatusScope.Enter();

            call_body callBody = body.cbody;
            if (callBody.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (callBody.prog != (uint)NLM_PROG_Program.Program)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_UNAVAIL);
            }

            if (callBody.vers != (uint)NLM_PROG_Program.Version_NLM4_VERS)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_MISMATCH,
                    mismatchLowVersion: (uint)NLM_PROG_Program.Version_NLM4_VERS,
                    mismatchHighVersion: (uint)NLM_PROG_Program.Version_NLM4_VERS);
            }

            switch (callBody.proc)
            {
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_NULL:
                    return HandleNull(request);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST:
                    return await HandleTestAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK:
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_NM_LOCK:
                    return await HandleLockAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_CANCEL:
                    return await HandleCancelAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK:
                    return await HandleUnlockAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED:
                    return await HandleGrantedAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST_MSG:
                    return await HandleMessageTestAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK_MSG:
                    return await HandleMessageLockAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_CANCEL_MSG:
                    return await HandleMessageCancelAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK_MSG:
                    return await HandleMessageUnlockAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED_MSG:
                    return await HandleMessageGrantedAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST_RES:
                    return HandleResultAck(request, nlm4_testres.ReadFrom);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK_RES:
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_CANCEL_RES:
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK_RES:
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED_RES:
                    return HandleResultAck(request, nlm4_res.ReadFrom);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_SHARE:
                    return await HandleShareAsync(request, unshare: false, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNSHARE:
                    return await HandleShareAsync(request, unshare: true, cancellationToken).ConfigureAwait(false);
                case (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_FREE_ALL:
                    return await HandleFreeAllAsync(request, cancellationToken).ConfigureAwait(false);
                default:
                    return RpcMessageFactory.CreateAcceptedReply(
                        xid: request.Header.xid,
                        status: accept_stat.PROC_UNAVAIL);
            }
        }

        private async Task<bool> ShouldDenyDuringGracePeriodAsync(NfsLockOperation operation, bool reclaim, CancellationToken cancellationToken)
        {
            if (_recoveryCoordinator.ShouldDenyDuringGracePeriod(operation, reclaim))
            {
                return true;
            }

            if (operation != NfsLockOperation.Test && (operation != NfsLockOperation.Lock || reclaim))
            {
                return false;
            }

            NfsGracePeriod? clusterGrace =
                await _server.Settings.State.ResolvedStore.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            return clusterGrace is not null && clusterGrace.IsActive(DateTimeOffset.UtcNow);
        }

        private async Task<RpcMessageEnvelope> HandleShareAsync(RpcMessageEnvelope request, bool unshare, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_shareargs.ReadFrom, out nlm4_shareargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            try
            {
                nlm4_shareres result = unshare
                    ? await _shares.UnshareAsync(arguments, cancellationToken).ConfigureAwait(false)
                    : await _shares.ShareAsync(
                        arguments,
                        await ShouldDenyDuringGracePeriodAsync(NfsLockOperation.Lock, arguments.reclaim, cancellationToken).ConfigureAwait(false),
                        cancellationToken).ConfigureAwait(false);
                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    result,
                    static (value, writer) => value.WriteTo(writer));
            }
            catch (InvalidDataException)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && exception is not XdrDataException)
            {
                NfsLockDisposition disposition = MapHostFailure(unshare ? NfsLockOperation.Unlock : NfsLockOperation.Lock, exception);
                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    NlmV4ShareSupport.CreateFailure(arguments, disposition),
                    static (value, writer) => value.WriteTo(writer));
            }
        }

        private async Task<RpcMessageEnvelope> HandleFreeAllAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_notify.ReadFrom, out nlm4_notify arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            if (string.IsNullOrEmpty(arguments.name))
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }

            IPAddress? sender = request.Connection?.RemoteEndPoint?.Address;
            if (sender is null || await _clientMonitor.MayFreeAsync(arguments.name, sender, cancellationToken).ConfigureAwait(false))
            {
                await ReleaseLocksOfCallerAsync(arguments.name, cancellationToken).ConfigureAwait(false);
            }

            return CreateSuccessReply(request.Header.xid);
        }

        /// <summary>
        /// Releases what a client held before it restarted, on this instance and in the state store, because its status monitor
        /// said so (SM_NOTIFY; X/Open XNFS Chapter 11). A notification that names a client this server never locked for, or that
        /// comes from another address than the client locked from, releases nothing.
        /// </summary>
        /// <param name="callerName">The name in the notification.</param>
        /// <param name="sender">The address the notification came from, or null when it is not known.</param>
        /// <param name="newState">The client's new state number.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when something was released.</returns>
        internal async Task<bool> ReleaseRestartedClientAsync(string callerName, IPAddress? sender, int newState, CancellationToken cancellationToken)
        {
            if (sender is null)
            {
                return false;
            }

            IReadOnlyList<NfsStateMonitoredClient> restarted =
                await _clientMonitor.FindRestartedAsync(callerName, sender, newState, cancellationToken).ConfigureAwait(false);
            if (restarted.Count == 0)
            {
                return false;
            }

            string ownInstance = _server.Settings.State.InstanceId;
            HashSet<string> instances = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < restarted.Count; index++)
            {
                instances.Add(restarted[index].InstanceId);
            }

            if (instances.Contains(ownInstance))
            {
                // Through the host first, which may hold locks of its own.
                await ReleaseLocksOfCallerAsync(callerName, cancellationToken).ConfigureAwait(false);
            }

            foreach (string instance in instances)
            {
                await _server.Settings.State.ResolvedStore.RemoveClientAsync(
                    StateStoreNfsLocking.CreateClientKey(instance, callerName),
                    cancellationToken).ConfigureAwait(false);
            }

            await _clientMonitor.ForgetAsync(restarted, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private async Task ReleaseLocksOfCallerAsync(string callerName, CancellationToken cancellationToken)
        {
            _shares.ReleaseAll(callerName);
            List<PendingBlockedLock> abandoned = new List<PendingBlockedLock>();
            lock (_syncRoot)
            {
                for (int index = _pendingBlockedLocks.Count - 1; index >= 0; index--)
                {
                    if (string.Equals(_pendingBlockedLocks[index].Request.Owner.CallerName, callerName, StringComparison.Ordinal))
                    {
                        abandoned.Add(_pendingBlockedLocks[index]);
                        _pendingBlockedLocks.RemoveAt(index);
                    }
                }
            }

            INfsLocking? locking = _server.Capabilities.TrackedLocking;
            if (locking is not null)
            {
                foreach (PendingBlockedLock pending in abandoned)
                {
                    await CancelPendingLockAsync(locking, pending, cancellationToken).ConfigureAwait(false);
                }

                IReadOnlyList<NfsLockRequest> unlocks = _heldLocks.TakeUnlocksFor(callerName, cancellationToken);
                foreach (NfsLockRequest unlock in unlocks)
                {
                    _ = await locking.ProcessLockAsync(unlock).ConfigureAwait(false);
                }

                if (unlocks.Count > 0)
                {
                    await TryWakePendingLocksAsync(locking, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// The disposition for a host or state-store failure during an NLM call. A client that gets an RPC error instead of an
        /// NLM status repeats the call without end.
        /// </summary>
        private static NfsLockDisposition MapHostFailure(NfsLockOperation operation, Exception exception)
        {
            if (exception is IHostStatusException chosen && chosen.HostStatus == HostStatusKind.TryAgainLater)
            {
                // NLM's only status that makes a client wait and ask again (X/Open XNFS Chapter 10).
                return NfsLockDisposition.DeniedGracePeriod;
            }

            if (exception is FileNotFoundException || exception is DirectoryNotFoundException)
            {
                return NfsLockDisposition.StaleFileHandle;
            }

            if ((operation == NfsLockOperation.Unlock || operation == NfsLockOperation.Cancel) && exception is not UnauthorizedAccessException)
            {
                // The client takes any other answer as done, and the lock would stay behind.
                return NfsLockDisposition.DeniedGracePeriod;
            }

            return NfsLockDisposition.Failed;
        }

        private async Task<bool> TryMonitorClientAsync(
            RpcMessageEnvelope request,
            NfsLockOperation operation,
            PreparedLockRequest prepared,
            bool reclaim,
            int state,
            CancellationToken cancellationToken)
        {
            // NM_LOCK is the call of a client that does not monitor and will not reclaim (X/Open XNFS Chapter 10).
            if (operation != NfsLockOperation.Lock
                || prepared.Request is null
                || request.Header.body?.cbody?.proc == (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_NM_LOCK)
            {
                return true;
            }

            return await _clientMonitor.TryMonitorAsync(request.Connection, prepared.Request.Owner.CallerName, state, reclaim, cancellationToken).ConfigureAwait(false);
        }

        private void RecordLockOutcome(NfsLockOperation operation, NfsLockRequest? lockRequest, NfsLockResponse response)
        {
            if (lockRequest is null || response.Disposition != NfsLockDisposition.Granted)
            {
                return;
            }

            if (operation == NfsLockOperation.Lock)
            {
                _heldLocks.RecordGranted(lockRequest);
            }
            else if (operation == NfsLockOperation.Unlock)
            {
                _heldLocks.RecordUnlocked(lockRequest);
            }
        }

        private static RpcMessageEnvelope CreateGarbageArgumentsReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.GARBAGE_ARGS);
        }

        private static RpcMessageEnvelope CreateSuccessReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.SUCCESS);
        }

        private static RpcMessageEnvelope HandleNull(RpcMessageEnvelope request)
        {
            if (request.ProcedurePayload.Length != 0)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }

            return CreateSuccessReply(request.Header.xid);
        }

        private static RpcMessageEnvelope HandleResultAck<TPayload>(
            RpcMessageEnvelope request,
            Func<XdrReader, TPayload> readPayload)
        {
            if (!TryReadPayload(request, readPayload, out _, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return CreateSuccessReply(request.Header.xid);
        }

        private static bool TryReadPayload<TPayload>(
            RpcMessageEnvelope request,
            Func<XdrReader, TPayload> readValue,
            out TPayload payload,
            out RpcMessageEnvelope? errorReply)
        {
            try
            {
                payload = Nfs3ProcedurePayloadCodec.ReadPayload(request.ProcedurePayload, readValue);
                errorReply = null;
                return true;
            }
            catch (XdrDataException)
            {
                payload = default!;
                errorReply = CreateGarbageArgumentsReply(request.Header.xid);
                return false;
            }
        }

        private async Task<RpcMessageEnvelope> HandleTestAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_testargs.ReadFrom, out nlm4_testargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            INfsLocking? locking = _server.Capabilities.TrackedLocking;
            if (locking is null)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROC_UNAVAIL);
            }

            try
            {
                byte[] cookieBytes = NlmLockingAdapter.ReadRequiredNetObject(arguments.cookie, "cookie", allowEmpty: true);
                if (await ShouldDenyDuringGracePeriodAsync(NfsLockOperation.Test, reclaim: false, cancellationToken).ConfigureAwait(false))
                {
                    return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                        request.Header.xid,
                        NlmLockingAdapter.CreateTestResult(cookieBytes, new NfsLockResponse(NfsLockDisposition.DeniedGracePeriod)),
                        static (value, writer) => value.WriteTo(writer));
                }

                (NfsLockResponse response, byte[] cookie) = await ProcessTestLikeRequestAsync(
                    locking,
                    NfsLockOperation.Test,
                    arguments.cookie,
                    arguments.exclusive,
                    arguments.alock,
                    cancellationToken).ConfigureAwait(false);

                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    NlmLockingAdapter.CreateTestResult(cookie, response),
                    static (value, writer) => value.WriteTo(writer));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidDataException)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }
            catch (Exception exception) when (exception is not XdrDataException)
            {
                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    NlmLockingAdapter.CreateTestResult(arguments.cookie?.Value ?? Array.Empty<byte>(), new NfsLockResponse(MapHostFailure(NfsLockOperation.Test, exception))),
                    static (value, writer) => value.WriteTo(writer));
            }
        }

        private async Task<RpcMessageEnvelope> HandleLockAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_lockargs.ReadFrom, out nlm4_lockargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleLockCoreAsync(
                request,
                arguments.cookie,
                arguments.block,
                arguments.exclusive,
                arguments.alock,
                arguments.reclaim,
                unchecked((int)(arguments.state?.Value ?? 0)),
                NfsLockOperation.Lock,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<RpcMessageEnvelope> HandleCancelAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_cancargs.ReadFrom, out nlm4_cancargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleLockCoreAsync(
                request,
                arguments.cookie,
                arguments.block,
                arguments.exclusive,
                arguments.alock,
                reclaim: false,
                state: 0,
                NfsLockOperation.Cancel,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<RpcMessageEnvelope> HandleUnlockAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_unlockargs.ReadFrom, out nlm4_unlockargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleLockCoreAsync(
                request,
                arguments.cookie,
                block: false,
                exclusive: false,
                arguments.alock,
                reclaim: false,
                state: 0,
                NfsLockOperation.Unlock,
                cancellationToken).ConfigureAwait(false);
        }

        private static Task<RpcMessageEnvelope> HandleGrantedAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadPayload(request, nlm4_testargs.ReadFrom, out nlm4_testargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return Task.FromResult(errorReply!);
            }

            // NLMPROC4_GRANTED is the server-to-client callback for a blocked LOCK (RFC 1813 6.2). This service keeps no
            // client-side blocked requests, so no call matches and the answer is NLM4_DENIED; it must not take a lock.
            nlm4_res result = new nlm4_res
            {
                cookie = new netobj { Value = arguments.cookie?.Value ?? Array.Empty<byte>() },
                stat = new nlm4_stat { stat = nlm4_stats.NLM4_DENIED },
            };
            return Task.FromResult(Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                request.Header.xid,
                result,
                static (value, writer) => value.WriteTo(writer)));
        }

        private async Task<RpcMessageEnvelope> HandleMessageTestAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_testargs.ReadFrom, out nlm4_testargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            INfsLocking? locking = _server.Capabilities.TrackedLocking;
            if (locking is null)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROC_UNAVAIL);
            }

            try
            {
                _ = await ProcessTestLikeRequestAsync(
                    locking,
                    NfsLockOperation.Test,
                    arguments.cookie,
                    arguments.exclusive,
                    arguments.alock,
                    cancellationToken).ConfigureAwait(false);
                return CreateSuccessReply(request.Header.xid);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidDataException)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }
        }

        private async Task<RpcMessageEnvelope> HandleMessageLockAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_lockargs.ReadFrom, out nlm4_lockargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleMessageLockCoreAsync(
                request,
                arguments.cookie,
                arguments.block,
                arguments.exclusive,
                arguments.alock,
                arguments.reclaim,
                unchecked((int)(arguments.state?.Value ?? 0)),
                NfsLockOperation.Lock,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<RpcMessageEnvelope> HandleMessageCancelAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_cancargs.ReadFrom, out nlm4_cancargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleMessageLockCoreAsync(
                request,
                arguments.cookie,
                arguments.block,
                arguments.exclusive,
                arguments.alock,
                reclaim: false,
                state: 0,
                NfsLockOperation.Cancel,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<RpcMessageEnvelope> HandleMessageUnlockAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, nlm4_unlockargs.ReadFrom, out nlm4_unlockargs arguments, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            return await HandleMessageLockCoreAsync(
                request,
                arguments.cookie,
                block: false,
                exclusive: false,
                arguments.alock,
                reclaim: false,
                state: 0,
                NfsLockOperation.Unlock,
                cancellationToken).ConfigureAwait(false);
        }

        private static Task<RpcMessageEnvelope> HandleMessageGrantedAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadPayload(request, nlm4_testargs.ReadFrom, out _, out RpcMessageEnvelope? errorReply))
            {
                return Task.FromResult(errorReply!);
            }

            // GRANTED_MSG is the asynchronous form of the GRANTED callback; with no client-side blocked requests there
            // is nothing to grant, and the procedure returns void.
            return Task.FromResult(CreateSuccessReply(request.Header.xid));
        }

        private async Task<(NfsLockResponse Response, byte[] Cookie)> ProcessTestLikeRequestAsync(
            INfsLocking locking,
            NfsLockOperation operation,
            netobj? cookie,
            bool exclusive,
            nlm4_lock? protocolLock,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(locking);
            byte[] cookieBytes = NlmLockingAdapter.ReadRequiredNetObject(cookie, "cookie", allowEmpty: true);
            PreparedLockRequest preparedRequest = await CreateLockRequestAsync(
                operation,
                protocolLock,
                exclusive,
                block: false,
                reclaim: false,
                state: 0,
                cancellationToken).ConfigureAwait(false);
            NfsLockResponse response = preparedRequest.EarlyResponse
                ?? await locking.ProcessLockAsync(preparedRequest.Request!).ConfigureAwait(false);
            return (response, cookieBytes);
        }

        private async Task<RpcMessageEnvelope> HandleLockCoreAsync(
            RpcMessageEnvelope request,
            netobj? cookie,
            bool block,
            bool exclusive,
            nlm4_lock? protocolLock,
            bool reclaim,
            int state,
            NfsLockOperation operation,
            CancellationToken cancellationToken)
        {
            INfsLocking? locking = _server.Capabilities.TrackedLocking;
            if (locking is null)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROC_UNAVAIL);
            }

            try
            {
                byte[] cookieBytes = NlmLockingAdapter.ReadRequiredNetObject(cookie, "cookie", allowEmpty: true);
                if (await ShouldDenyDuringGracePeriodAsync(operation, reclaim, cancellationToken).ConfigureAwait(false))
                {
                    return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                        request.Header.xid,
                        NlmLockingAdapter.CreateResult(cookieBytes, new NfsLockResponse(NfsLockDisposition.DeniedGracePeriod)),
                        static (value, writer) => value.WriteTo(writer));
                }

                PreparedLockRequest preparedRequest = await CreateLockRequestAsync(
                    operation,
                    protocolLock,
                    exclusive,
                    block,
                    reclaim,
                    state,
                    cancellationToken).ConfigureAwait(false);
                if (!await TryMonitorClientAsync(request, operation, preparedRequest, reclaim, state, cancellationToken).ConfigureAwait(false))
                {
                    preparedRequest = PreparedLockRequest.FromDisposition(NfsLockDisposition.DeniedNoLocks);
                }

                NfsLockResponse response = preparedRequest.EarlyResponse
                    ?? await locking.ProcessLockAsync(preparedRequest.Request!).ConfigureAwait(false);
                if (preparedRequest.EarlyResponse is null)
                {
                    RecordLockOutcome(operation, preparedRequest.Request, response);
                }

                if (operation == NfsLockOperation.Lock && block && response.Disposition == NfsLockDisposition.Blocked && preparedRequest.Request is not null)
                {
                    TrackPendingBlockedLock(cookieBytes, preparedRequest.FileHandleBytes!, preparedRequest.Request);
                }
                else if (preparedRequest.Request is not null)
                {
                    RemovePendingBlockedLock(preparedRequest.Request);
                }

                if (operation == NfsLockOperation.Cancel && response.Disposition == NfsLockDisposition.Granted && preparedRequest.Request is not null)
                {
                    RemovePendingBlockedLock(preparedRequest.Request);
                }

                if (operation == NfsLockOperation.Unlock && response.Disposition == NfsLockDisposition.Granted)
                {
                    await TryWakePendingLocksAsync(locking, cancellationToken).ConfigureAwait(false);
                }

                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    NlmLockingAdapter.CreateResult(cookieBytes, response),
                    static (value, writer) => value.WriteTo(writer));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidDataException)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }
            catch (Exception exception) when (exception is not XdrDataException)
            {
                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    NlmLockingAdapter.CreateResult(cookie?.Value ?? Array.Empty<byte>(), new NfsLockResponse(MapHostFailure(operation, exception))),
                    static (value, writer) => value.WriteTo(writer));
            }
        }

        private async Task<RpcMessageEnvelope> HandleMessageLockCoreAsync(
            RpcMessageEnvelope request,
            netobj? cookie,
            bool block,
            bool exclusive,
            nlm4_lock? protocolLock,
            bool reclaim,
            int state,
            NfsLockOperation operation,
            CancellationToken cancellationToken)
        {
            INfsLocking? locking = _server.Capabilities.TrackedLocking;
            if (locking is null)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROC_UNAVAIL);
            }

            try
            {
                byte[] cookieBytes = NlmLockingAdapter.ReadRequiredNetObject(cookie, "cookie", allowEmpty: true);
                if (await ShouldDenyDuringGracePeriodAsync(operation, reclaim, cancellationToken).ConfigureAwait(false))
                {
                    return CreateSuccessReply(request.Header.xid);
                }

                PreparedLockRequest preparedRequest = await CreateLockRequestAsync(
                    operation,
                    protocolLock,
                    exclusive,
                    block,
                    reclaim,
                    state,
                    cancellationToken).ConfigureAwait(false);
                if (preparedRequest.EarlyResponse is null
                    && await TryMonitorClientAsync(request, operation, preparedRequest, reclaim, state, cancellationToken).ConfigureAwait(false))
                {
                    NfsLockResponse response = await locking.ProcessLockAsync(preparedRequest.Request!).ConfigureAwait(false);
                    RecordLockOutcome(operation, preparedRequest.Request, response);
                    if (operation == NfsLockOperation.Lock && block && response.Disposition == NfsLockDisposition.Blocked)
                    {
                        TrackPendingBlockedLock(cookieBytes, preparedRequest.FileHandleBytes!, preparedRequest.Request!);
                    }
                    else
                    {
                        RemovePendingBlockedLock(preparedRequest.Request!);
                    }

                    if (operation == NfsLockOperation.Cancel && response.Disposition == NfsLockDisposition.Granted)
                    {
                        RemovePendingBlockedLock(preparedRequest.Request!);
                    }

                    if (operation == NfsLockOperation.Unlock && response.Disposition == NfsLockDisposition.Granted)
                    {
                        await TryWakePendingLocksAsync(locking, cancellationToken).ConfigureAwait(false);
                    }
                }

                return CreateSuccessReply(request.Header.xid);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidDataException)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }
        }

        private async Task<PreparedLockRequest> CreateLockRequestAsync(
            NfsLockOperation operation,
            nlm4_lock? protocolLock,
            bool exclusive,
            bool block,
            bool reclaim,
            int state,
            CancellationToken cancellationToken)
        {
            nlm4_lock decodedLock = protocolLock
                ?? throw new InvalidDataException("The decoded NLM v4 payload omitted the lock arm.");
            byte[] fileHandleBytes = NlmLockingAdapter.ReadRequiredNetObject(decodedLock.fh, "nlm4_lock.fh");
            byte[] ownerHandleBytes = NlmLockingAdapter.ReadRequiredNetObject(decodedLock.oh, "nlm4_lock.oh");
            NfsFileHandleResolution resolution =
                await _server.ResolveFileHandleAsync(new NfsFileHandle(fileHandleBytes), cancellationToken).ConfigureAwait(false);

            if (!resolution.Found || resolution.Target is null)
            {
                return PreparedLockRequest.FromDisposition(NfsLockDisposition.StaleFileHandle);
            }

            NfsFileHandleTarget target = resolution.Target;
            NfsGetPathInfoResponse pathInfoResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(target.SourcePath, cancellationToken)).ConfigureAwait(false);

            if (!pathInfoResponse.PathInfo.Exists)
            {
                return PreparedLockRequest.FromDisposition(NfsLockDisposition.StaleFileHandle);
            }

            if (pathInfoResponse.PathInfo.Kind != NfsPathKind.File)
            {
                return PreparedLockRequest.FromDisposition(NfsLockDisposition.Failed);
            }

            return PreparedLockRequest.FromRequest(
                NlmLockingAdapter.CreateRequest(
                    operation,
                    target,
                    decodedLock,
                    ownerHandleBytes,
                    exclusive,
                    block,
                    reclaim,
                    state,
                    cancellationToken),
                fileHandleBytes);
        }

        private void TrackPendingBlockedLock(byte[] cookie, byte[] fileHandleBytes, NfsLockRequest request)
        {
            PendingBlockedLock pendingBlockedLock = PendingBlockedLock.FromRequest(cookie, fileHandleBytes, request);

            lock (_syncRoot)
            {
                for (int index = 0; index < _pendingBlockedLocks.Count; index++)
                {
                    if (_pendingBlockedLocks[index].MatchesIdentity(request))
                    {
                        _pendingBlockedLocks[index] = pendingBlockedLock;
                        return;
                    }
                }

                _pendingBlockedLocks.Add(pendingBlockedLock);
            }
        }

        private void RemovePendingBlockedLock(NfsLockRequest request)
        {
            lock (_syncRoot)
            {
                for (int index = _pendingBlockedLocks.Count - 1; index >= 0; index--)
                {
                    if (_pendingBlockedLocks[index].MatchesIdentity(request))
                    {
                        _pendingBlockedLocks.RemoveAt(index);
                    }
                }
            }
        }

        private async Task TryWakePendingLocksAsync(INfsLocking locking, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PendingBlockedLock[] pendingSnapshot;
                lock (_syncRoot)
                {
                    if (_pendingBlockedLocks.Count == 0)
                    {
                        return;
                    }

                    pendingSnapshot = _pendingBlockedLocks.ToArray();
                }

                bool madeProgress = false;
                for (int index = 0; index < pendingSnapshot.Length; index++)
                {
                    PendingBlockedLock pendingBlockedLock = pendingSnapshot[index];
                    NfsLockResponse testResponse =
                        await locking.ProcessLockAsync(pendingBlockedLock.CreateTestRequest(cancellationToken)).ConfigureAwait(false);

                    if (testResponse.Disposition == NfsLockDisposition.Denied
                        || testResponse.Disposition == NfsLockDisposition.Blocked)
                    {
                        continue;
                    }

                    if (testResponse.Disposition != NfsLockDisposition.Granted)
                    {
                        await CancelPendingLockAsync(locking, pendingBlockedLock, cancellationToken).ConfigureAwait(false);
                        RemovePendingBlockedLock(pendingBlockedLock.Request);
                        madeProgress = true;
                        continue;
                    }

                    NlmV4GrantedCallbackStatus callbackStatus =
                        await _grantedCallbackDispatcher.DispatchGrantedAsync(
                            pendingBlockedLock.CreateGrantedCallback(),
                            cancellationToken).ConfigureAwait(false);

                    if (callbackStatus == NlmV4GrantedCallbackStatus.Failed)
                    {
                        continue;
                    }

                    if (callbackStatus == NlmV4GrantedCallbackStatus.Denied)
                    {
                        await CancelPendingLockAsync(locking, pendingBlockedLock, cancellationToken).ConfigureAwait(false);
                        RemovePendingBlockedLock(pendingBlockedLock.Request);
                        madeProgress = true;
                        continue;
                    }

                    NfsLockResponse grantResponse =
                        await locking.ProcessLockAsync(pendingBlockedLock.CreateGrantRequest(cancellationToken)).ConfigureAwait(false);

                    if (grantResponse.Disposition == NfsLockDisposition.Granted)
                    {
                        _heldLocks.RecordGranted(pendingBlockedLock.Request);
                        RemovePendingBlockedLock(pendingBlockedLock.Request);
                        madeProgress = true;
                        continue;
                    }

                    if (grantResponse.Disposition != NfsLockDisposition.Blocked)
                    {
                        await CancelPendingLockAsync(locking, pendingBlockedLock, cancellationToken).ConfigureAwait(false);
                        RemovePendingBlockedLock(pendingBlockedLock.Request);
                        madeProgress = true;
                    }
                }

                if (!madeProgress)
                {
                    return;
                }
            }
        }

        private static Task CancelPendingLockAsync(
            INfsLocking locking,
            PendingBlockedLock pendingBlockedLock,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(locking);
            ArgumentNullException.ThrowIfNull(pendingBlockedLock);
            return locking.ProcessLockAsync(pendingBlockedLock.CreateCancelRequest(cancellationToken));
        }

        private sealed class PreparedLockRequest
        {
            private PreparedLockRequest(NfsLockRequest? request, NfsLockResponse? earlyResponse, byte[]? fileHandleBytes)
            {
                Request = request;
                EarlyResponse = earlyResponse;
                FileHandleBytes = fileHandleBytes;
            }

            internal NfsLockRequest? Request { get; }

            internal NfsLockResponse? EarlyResponse { get; }

            internal byte[]? FileHandleBytes { get; }

            internal static PreparedLockRequest FromDisposition(NfsLockDisposition disposition)
            {
                return new PreparedLockRequest(request: null, new NfsLockResponse(disposition), fileHandleBytes: null);
            }

            internal static PreparedLockRequest FromRequest(NfsLockRequest request, byte[] fileHandleBytes)
            {
                ArgumentNullException.ThrowIfNull(request);
                ArgumentNullException.ThrowIfNull(fileHandleBytes);
                return new PreparedLockRequest(request, earlyResponse: null, fileHandleBytes.AsSpan().ToArray());
            }
        }

        private sealed class PendingBlockedLock
        {
            private readonly byte[] _cookie;
            private readonly byte[] _fileHandle;

            private PendingBlockedLock(byte[] cookie, byte[] fileHandle, NfsLockRequest request)
            {
                _cookie = cookie;
                _fileHandle = fileHandle;
                Request = request;
            }

            internal NfsLockRequest Request { get; }

            internal static PendingBlockedLock FromRequest(byte[] cookie, byte[] fileHandle, NfsLockRequest request)
            {
                ArgumentNullException.ThrowIfNull(cookie);
                ArgumentNullException.ThrowIfNull(fileHandle);
                ArgumentNullException.ThrowIfNull(request);
                return new PendingBlockedLock(cookie.AsSpan().ToArray(), fileHandle.AsSpan().ToArray(), request);
            }

            internal bool MatchesIdentity(NfsLockRequest request)
            {
                ArgumentNullException.ThrowIfNull(request);
                return string.Equals(Request.Target.SourcePath, request.Target.SourcePath, StringComparison.Ordinal)
                    && string.Equals(Request.Target.ExportPath, request.Target.ExportPath, StringComparison.Ordinal)
                    && Request.Range.Offset == request.Range.Offset
                    && Request.Range.Length == request.Range.Length
                    && Request.Exclusive == request.Exclusive
                    && Request.Owner.ProcessId == request.Owner.ProcessId
                    && string.Equals(Request.Owner.CallerName, request.Owner.CallerName, StringComparison.Ordinal)
                    && Request.Owner.OwnerHandle.Span.SequenceEqual(request.Owner.OwnerHandle.Span);
            }

            internal NfsLockRequest CreateTestRequest(CancellationToken cancellationToken)
            {
                return new NfsLockRequest(
                    NfsLockOperation.Test,
                    Request.Target,
                    Request.Owner,
                    Request.Range,
                    Request.Exclusive,
                    block: false,
                    Request.Reclaim,
                    Request.State,
                    cancellationToken);
            }

            internal NfsLockRequest CreateGrantRequest(CancellationToken cancellationToken)
            {
                return new NfsLockRequest(
                    NfsLockOperation.Lock,
                    Request.Target,
                    Request.Owner,
                    Request.Range,
                    Request.Exclusive,
                    block: false,
                    Request.Reclaim,
                    Request.State,
                    cancellationToken);
            }

            internal NfsLockRequest CreateCancelRequest(CancellationToken cancellationToken)
            {
                return new NfsLockRequest(
                    NfsLockOperation.Cancel,
                    Request.Target,
                    Request.Owner,
                    Request.Range,
                    Request.Exclusive,
                    block: true,
                    Request.Reclaim,
                    Request.State,
                    cancellationToken);
            }

            internal NlmV4GrantedCallback CreateGrantedCallback()
            {
                return new NlmV4GrantedCallback(
                    Request.Owner.CallerName,
                    _cookie,
                    _fileHandle,
                    Request.Owner.OwnerHandle,
                    Request.Owner.ProcessId,
                    Request.Range.Offset,
                    Request.Range.Length,
                    Request.Exclusive);
            }
        }
    }
}
