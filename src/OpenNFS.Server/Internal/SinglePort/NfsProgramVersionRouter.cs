namespace OpenNFS.Server.Internal.SinglePort
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Routes NFS program 100003 calls that arrive on one listener to the NFSv3 or NFSv4.x service that is enabled for them.
    /// </summary>
    /// <remarks>
    /// The RPC program version selects NFSv3 or NFSv4 (RFC 5531 Section 9: an unsupported version gets PROG_MISMATCH with the
    /// lowest and highest supported versions). Within version 4, the COMPOUND minorversion selects NFSv4.0, 4.1, or 4.2
    /// (RFC 7530 Section 16.2.3, RFC 8881 Section 2.7 and Section 16.2.3: an unsupported minor version gets
    /// NFS4ERR_MINOR_VERS_MISMATCH with an empty result array, which takes precedence over every other error, so only the tag and
    /// minorversion are decoded before routing).
    /// </remarks>
    internal sealed class NfsProgramVersionRouter
    {
        internal const uint NfsProgram = 100003;
        internal const uint NfsVersion3 = 3;
        internal const uint NfsVersion4 = 4;
        internal const uint NullProcedure = 0;
        internal const uint CompoundProcedure = 1;
        internal const int Nfs4ErrMinorVersMismatch = 10021;

        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? _nfsV3;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? _nfs40;
        private readonly Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? _nfs41;
        private readonly Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? _nfs42;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> _localReplies;

        internal NfsProgramVersionRouter(
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? nfsV3,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? nfs40,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? nfs41,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? nfs42)
        {
            if (nfsV3 is null && nfs40 is null && nfs41 is null && nfs42 is null)
            {
                throw new ArgumentException("The single NFS listener needs at least one enabled NFS version.");
            }

            _nfsV3 = nfsV3;
            _nfs40 = nfs40;
            _nfs41 = nfs41;
            _nfs42 = nfs42;
            _localReplies = OpenNfsServerInstrumentation.InstrumentHandler(
                (request, cancellationToken) => Task.FromResult(CreateLocalReply(request)));
        }

        internal bool ServesVersion4 => _nfs40 is not null || _nfs41 is not null || _nfs42 is not null;

        internal uint LowestVersion => _nfsV3 is not null ? NfsVersion3 : NfsVersion4;

        internal uint HighestVersion => ServesVersion4 ? NfsVersion4 : NfsVersion3;

        internal Task<RpcMessageEnvelope> DispatchAsync(
            RpcMessageEnvelope request,
            string connectionIdentity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            call_body? call = request.Header.body?.cbody;
            if (request.Header.body?.mtype != msg_type.CALL || call is null)
            {
                throw new ArgumentException("The single NFS listener requires an ONC RPC call envelope.", nameof(request));
            }

            if (call.rpcvers != RpcProtocolConstants.RpcVersion || call.prog != NfsProgram)
            {
                return _localReplies(request, cancellationToken);
            }

            if (call.vers == NfsVersion3 && _nfsV3 is not null)
            {
                return _nfsV3(request, cancellationToken);
            }

            if (call.vers != NfsVersion4 || !ServesVersion4)
            {
                return _localReplies(request, cancellationToken);
            }

            if (call.proc == NullProcedure)
            {
                return DispatchMinorVersion(SelectNullMinorVersion(), request, connectionIdentity, cancellationToken);
            }

            if (call.proc != CompoundProcedure)
            {
                return _localReplies(request, cancellationToken);
            }

            if (!TryReadMinorVersion(request.ProcedurePayload, out uint minorVersion) || !IsMinorVersionEnabled(minorVersion))
            {
                return _localReplies(request, cancellationToken);
            }

            return DispatchMinorVersion(minorVersion, request, connectionIdentity, cancellationToken);
        }

        internal bool IsMinorVersionEnabled(uint minorVersion)
        {
            switch (minorVersion)
            {
                case 0:
                    return _nfs40 is not null;
                case 1:
                    return _nfs41 is not null;
                case 2:
                    return _nfs42 is not null;
                default:
                    return false;
            }
        }

        internal static bool TryReadMinorVersion(ReadOnlyMemory<byte> payload, out uint minorVersion)
        {
            return TryReadCompoundHeader(payload, out _, out minorVersion);
        }

        internal static byte[] CreateMinorVersionMismatchResult(byte[] tag)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteInt32(Nfs4ErrMinorVersMismatch);
            writer.WriteVariableOpaque(tag);
            writer.WriteUInt32(0);
            return writer.ToArray();
        }

        private static bool TryReadCompoundHeader(ReadOnlyMemory<byte> payload, out byte[] tag, out uint minorVersion)
        {
            try
            {
                XdrReader reader = new XdrReader(payload);
                tag = reader.ReadVariableOpaque();
                minorVersion = reader.ReadUInt32();
                return true;
            }
            catch (XdrDataException)
            {
                tag = Array.Empty<byte>();
                minorVersion = 0;
                return false;
            }
        }

        private uint SelectNullMinorVersion()
        {
            if (_nfs40 is not null)
            {
                return 0;
            }

            return _nfs41 is not null ? 1U : 2U;
        }

        private Task<RpcMessageEnvelope> DispatchMinorVersion(
            uint minorVersion,
            RpcMessageEnvelope request,
            string connectionIdentity,
            CancellationToken cancellationToken)
        {
            switch (minorVersion)
            {
                case 0:
                    return _nfs40!(request, cancellationToken);
                case 1:
                    return _nfs41!(request, connectionIdentity, cancellationToken);
                default:
                    return _nfs42!(request, connectionIdentity, cancellationToken);
            }
        }

        private RpcMessageEnvelope CreateLocalReply(RpcMessageEnvelope request)
        {
            call_body call = request.Header.body!.cbody!;
            uint xid = request.Header.xid;

            if (call.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: xid,
                    status: reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (call.prog != NfsProgram)
            {
                return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.PROG_UNAVAIL);
            }

            if (call.vers != NfsVersion4 || !ServesVersion4)
            {
                if (call.vers == NfsVersion3 && _nfsV3 is not null)
                {
                    throw new InvalidOperationException("An enabled NFSv3 call must not reach the local reply path.");
                }

                return RpcMessageFactory.CreateAcceptedReply(
                    xid: xid,
                    status: accept_stat.PROG_MISMATCH,
                    mismatchLowVersion: LowestVersion,
                    mismatchHighVersion: HighestVersion);
            }

            if (call.proc != CompoundProcedure)
            {
                return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.PROC_UNAVAIL);
            }

            if (!TryReadCompoundHeader(request.ProcedurePayload, out byte[] tag, out _))
            {
                return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.GARBAGE_ARGS);
            }

            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.SUCCESS,
                procedurePayload: CreateMinorVersionMismatchResult(tag));
        }
    }
}
