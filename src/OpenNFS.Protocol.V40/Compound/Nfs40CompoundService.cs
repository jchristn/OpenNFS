namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;

    internal sealed class Nfs40CompoundService
    {
        private readonly Nfs40CompoundExecutor _executor;
        private readonly Nfs40DuplicateRequestCache _duplicateRequests;

        internal Nfs40CompoundService(OpenNfsServer server)
            : this(server, leaseWindow: null, gracePeriodDuration: null, utcNow: null)
        {
        }

        internal Nfs40CompoundService(
            OpenNfsServer server,
            TimeSpan? leaseWindow,
            TimeSpan? gracePeriodDuration,
            Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            _executor = new Nfs40CompoundExecutor(server, leaseWindow, gracePeriodDuration, utcNow);
            _duplicateRequests = new Nfs40DuplicateRequestCache(utcNow);

            // Lease expiry must not depend on another request arriving; the sweeper holds the executor weakly, so it stops
            // once the listener that owns this service is gone.
            Nfs40LeaseSweeper.Start(_executor);
        }

        internal Nfs40CompoundExecutor Executor => _executor;

        internal bool IsGracePeriodActive()
        {
            return _executor.IsGracePeriodActive();
        }

        internal void SimulateRecovery()
        {
            _executor.SimulateRecovery();
        }

        internal async Task<RpcMessageEnvelope> DispatchAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            // RFC 7530 5.8.1.11: lease_time reports this listener's lease.
            Nfs40LeaseTimeScope.Seconds = _executor.LeaseSeconds;

            rpc_msg_body? body = request.Header.body;
            if (body?.mtype != msg_type.CALL || body.cbody is null)
            {
                throw new ArgumentException("The NFSv4.0 COMPOUND service requires an ONC RPC call envelope.", nameof(request));
            }

            call_body callBody = body.cbody;
            if (callBody.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (callBody.prog != (uint)NFS4_PROGRAM_Program.Program)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_UNAVAIL);
            }

            if (callBody.vers != (uint)NFS4_PROGRAM_Program.Version_NFS_V4)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_MISMATCH,
                    mismatchLowVersion: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                    mismatchHighVersion: (uint)NFS4_PROGRAM_Program.Version_NFS_V4);
            }

            // RPCSEC_GSS is processed by the connection-level filter before dispatch (RFC 2203 Section 5.3.3.1).
            RpcMessageEnvelope? unauthenticated = NfsRpcSecGssGuard.RejectUnauthenticated(request);
            if (unauthenticated is not null)
            {
                return unauthenticated;
            }

            switch (callBody.proc)
            {
                case (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_NULL:
                    return HandleNull(request);

                case (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND:
                    return await HandleCompoundAsync(request, cancellationToken).ConfigureAwait(false);

                default:
                    return RpcMessageFactory.CreateAcceptedReply(
                        xid: request.Header.xid,
                        status: accept_stat.PROC_UNAVAIL);
            }
        }

        private static RpcMessageEnvelope CreateGarbageArgumentsReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.GARBAGE_ARGS);
        }

        private static RpcMessageEnvelope HandleNull(RpcMessageEnvelope request)
        {
            if (request.ProcedurePayload.Length != 0)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }

            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS);
        }

        private async Task<RpcMessageEnvelope> HandleCompoundAsync(
            RpcMessageEnvelope request,
            CancellationToken cancellationToken)
        {
            // RFC 7530 Section 15.2.4: operations are decoded one at a time, so an undecodable operation gets NFS4ERR_BADXDR
            // after the results of the operations before it; only an undecodable COMPOUND header is GARBAGE_ARGS.
            Nfs40DecodedCompound? decoded = Nfs40CompoundDecoder.Decode(request.ProcedurePayload);
            if (decoded is null)
            {
                return CreateGarbageArgumentsReply(request.Header.xid);
            }

            COMPOUND4args arguments = decoded.Arguments;

            // RFC 7530 16.33.5 and 16.34.5: a retransmitted non-idempotent call is answered from the duplicate request
            // cache instead of being executed again.
            string? duplicateKey = Nfs40DuplicateRequestCache.CreateKey(request, arguments);
            if (duplicateKey is not null && _duplicateRequests.Find(duplicateKey) is COMPOUND4res cachedResponse)
            {
                return Nfs40CompoundPayloadCodec.CreateAcceptedSuccessReply(request.Header.xid, cachedResponse);
            }

            using NfsCallerContextScopeHandle callerScope = NfsCallerContextScope.Enter(
                NfsCallerContextFactory.Create(request, authenticatedCall: null, protocolVersion: 4, minorVersion: (int)Math.Min(arguments.minorversion, int.MaxValue), cancellationToken));
            COMPOUND4res response = await _executor.ExecuteAsync(arguments, decoded.DecodeFailure, decoded.DecodeFailureStatus, cancellationToken).ConfigureAwait(false);
            if (duplicateKey is not null)
            {
                _duplicateRequests.Record(duplicateKey, response);
            }

            return Nfs40CompoundPayloadCodec.CreateAcceptedSuccessReply(request.Header.xid, response);
        }
    }
}
