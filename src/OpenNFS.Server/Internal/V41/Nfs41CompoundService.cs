namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Internal.SinglePort;
    using OpenNFS.Server.Internal.State;

    /// <summary>
    /// The NFSv4 program (100003, version 4) dispatcher for minor version 1, and for minor version 2 when it is built with
    /// the NFSv4.2 extension (RFC 7862 Section 1.2): NULL and COMPOUND.
    /// </summary>
    internal sealed class Nfs41CompoundService : INfsRevocableState
    {
        private const uint AuthNoneFlavor = 0U;
        private const uint AuthSysFlavor = 1U;
        private const uint RpcSecGssFlavor = 6U;

        private readonly Nfs41CompoundExecutor _Executor;

        internal Nfs41CompoundService(Nfs41OperationServices services)
            : this(services, null, true)
        {
        }

        /// <summary>
        /// Creates a dispatcher over shared services, so several listeners (and minor versions 1 and 2) see the same client
        /// IDs, sessions and state (RFC 8881 Section 2.4).
        /// </summary>
        internal Nfs41CompoundService(Nfs41OperationServices services, INfs41MinorVersionExtension? extension, bool servesMinorVersion1)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Executor = new Nfs41CompoundExecutor(services, extension, servesMinorVersion1);
            services.Server.RevocableStates.Register(this);
        }

        internal Nfs41OperationServices Services => _Executor.Services;

        internal async Task<RpcMessageEnvelope> DispatchAsync(RpcMessageEnvelope request, string connectionId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
            cancellationToken.ThrowIfCancellationRequested();

            rpc_msg_body? body = request.Header.body;
            if (body?.mtype != msg_type.CALL || body.cbody is null)
            {
                throw new ArgumentException("The NFSv4.1 COMPOUND service requires an ONC RPC call envelope.", nameof(request));
            }

            call_body call = body.cbody;
            if (call.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (call.prog != (uint)NFS4_PROGRAM_Program.Program)
            {
                return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.PROG_UNAVAIL);
            }

            if (call.vers != (uint)NFS4_PROGRAM_Program.Version_NFS_V4)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_MISMATCH,
                    mismatchLowVersion: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                    mismatchHighVersion: (uint)NFS4_PROGRAM_Program.Version_NFS_V4);
            }

            // RFC 8881 2.10.3.1: the backchannel runs on connections the client opened; remember this one's channel.
            OpenNFS.Rpc.Transport.RpcServerConnectionChannel? channel = OpenNFS.Rpc.Transport.RpcServerConnectionChannel.Current;
            if (channel is not null && string.Equals(channel.Identity, connectionId, StringComparison.Ordinal))
            {
                _Executor.Services.Delegations.RegisterChannel(connectionId, channel);
            }

            Nfs41RequestContext? context = CreateRequestContext(call, connectionId, request.ProcedurePayload.Length, out auth_stat authenticationStatus);
            if (context is null)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.AUTH_ERROR,
                    authenticationStatus: authenticationStatus);
            }

            switch (call.proc)
            {
                case (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_NULL:
                    if (request.ProcedurePayload.Length != 0)
                    {
                        return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.GARBAGE_ARGS);
                    }

                    return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.SUCCESS);

                case (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND:
                    byte[]? reply;
                    if (_Executor.Services.RemovedFiles is not null)
                    {
                        // Another instance may have renamed, or kept after a removal, a file this instance's clients hold.
                        await _Executor.Services.RemovedFiles.ApplyMovesOfOtherInstancesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    int minorVersion = NfsProgramVersionRouter.TryReadMinorVersion(request.ProcedurePayload, out uint wireMinorVersion)
                        ? (int)Math.Min(wireMinorVersion, (uint)int.MaxValue)
                        : 1;
                    using (NfsCallerContextScopeHandle callerScope = NfsCallerContextScope.Enter(
                        NfsCallerContextFactory.Create(request, authenticatedCall: null, protocolVersion: 4, minorVersion: minorVersion, cancellationToken)))
                    {
                        reply = await _Executor.ExecuteAsync(request.ProcedurePayload, context, cancellationToken).ConfigureAwait(false);
                    }

                    await ReleaseHostLocksAsync(cancellationToken).ConfigureAwait(false);
                    if (reply is null)
                    {
                        return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.GARBAGE_ARGS);
                    }

                    return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.SUCCESS, procedurePayload: reply);

                default:
                    return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.PROC_UNAVAIL);
            }
        }

        /// <summary>
        /// Expires clients whose lease ran out (RFC 8881 8.3) and releases their host-held byte-range locks.
        /// </summary>
        internal async Task SweepLeasesAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<Nfs41HostLockRelease> releases = _Executor.Services.State.ExpireLeases();
            await FlushStoreAsync(cancellationToken).ConfigureAwait(false);
            await _Executor.Locks.ReleaseHostLocksAsync(releases, cancellationToken).ConfigureAwait(false);
            releases = _Executor.Services.State.DrainHostReleases();
            if (releases.Count > 0)
            {
                // Clients whose lease in the shared state store ended were removed by the flush.
                await _Executor.Locks.ReleaseHostLocksAsync(releases, cancellationToken).ConfigureAwait(false);
            }

            await _Executor.Services.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        async Task<NfsStateRevocationResult> INfsRevocableState.RevokeAsync(NfsStateRevocation revocation, CancellationToken cancellationToken)
        {
            Nfs41StateManager state = _Executor.Services.State;
            await state.RevocationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                NfsStateRevocationResult result = state.Revoke(revocation, out IReadOnlyList<Nfs41HostLockRelease> releases);
                if (result.Any)
                {
                    try
                    {
                        // Here a failed write to the store must reach the caller, who asked for the state to be gone everywhere.
                        await state.FlushStoreAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        // The client has lost the locks by now, so nothing may keep them from being released.
                        await _Executor.Locks.ReleaseHostLocksAsync(releases, CancellationToken.None).ConfigureAwait(false);
                    }

                    await ReleaseHostLocksAsync(cancellationToken).ConfigureAwait(false);
                }

                return result;
            }
            finally
            {
                state.RevocationGate.Release();
            }
        }

        private async Task FlushStoreAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _Executor.Services.State.FlushStoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // A failed write to the shared state store must not fail the reply already produced; the next flush
                // renews the client records, and removals are idempotent.
            }
        }

        internal void ConnectionClosed(string connectionId)
        {
            _Executor.Services.State.ConnectionClosed(connectionId);
            _Executor.Services.Delegations.ConnectionClosed(connectionId);
        }

        private static Nfs41RequestContext? CreateRequestContext(call_body call, string connectionId, int payloadSize, out auth_stat failure)
        {
            failure = auth_stat.AUTH_OK;
            opaque_auth? credential = call.cred;
            uint flavor = credential?.flavor is null ? AuthNoneFlavor : (uint)credential.flavor.Value;
            int requestSize = payloadSize + 40 + (credential?.body?.Length ?? 0);
            if (flavor == AuthNoneFlavor)
            {
                return new Nfs41RequestContext(connectionId, "none", flavor, null, null, requestSize);
            }

            if (flavor == AuthSysFlavor)
            {
                authsys_parms parameters;
                try
                {
                    parameters = RpcAuthenticationCodec.ReadSystem(credential!);
                }
                catch (XdrDataException)
                {
                    failure = auth_stat.AUTH_BADCRED;
                    return null;
                }
                catch (ArgumentException)
                {
                    failure = auth_stat.AUTH_BADCRED;
                    return null;
                }

                return new Nfs41RequestContext(connectionId, "sys:" + parameters.uid.ToString(CultureInfo.InvariantCulture), flavor, parameters.uid, parameters.gid, requestSize);
            }

            if (flavor == RpcSecGssFlavor)
            {
                // The connection-level RPCSEC_GSS filter verified the header checksum, the sequence number and the body
                // (RFC 2203 Section 5.3.3.1) before dispatch; a GSS call without that authentication is refused.
                RpcSecGssAuthenticatedCall? authenticated = RpcSecGssCallScope.Current;
                if (authenticated?.Context is null)
                {
                    failure = auth_stat.AUTH_TOOWEAK;
                    return null;
                }

                return new Nfs41RequestContext(connectionId, "gss:" + authenticated.Context.InitiatorPrincipal, flavor, null, null, requestSize);
            }

            failure = auth_stat.AUTH_BADCRED;
            return null;
        }

        private async Task ReleaseHostLocksAsync(CancellationToken cancellationToken)
        {
            await FlushStoreAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<Nfs41HostLockRelease> releases = _Executor.Services.State.DrainHostReleases();
            if (releases.Count > 0)
            {
                await _Executor.Locks.ReleaseHostLocksAsync(releases, cancellationToken).ConfigureAwait(false);
            }

            await _Executor.Services.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
