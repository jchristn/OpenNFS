namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Buffers.Binary;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.HostStatus;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    internal abstract class Nfs3ProcedureHandlerBase<TArguments, TResult> : INfs3ProcedureHandler
    {
        private readonly Func<XdrReader, TArguments> _readArguments;

        protected Nfs3ProcedureHandlerBase(uint procedureNumber, Func<XdrReader, TArguments> readArguments)
        {
            ArgumentNullException.ThrowIfNull(readArguments);

            ProcedureNumber = procedureNumber;
            _readArguments = readArguments;
        }

        public uint ProcedureNumber { get; }

        public async Task<RpcMessageEnvelope> HandleAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            TArguments arguments;
            try
            {
                arguments = Nfs3ProcedurePayloadCodec.ReadPayload(request.ProcedurePayload, _readArguments);
            }
            catch (XdrDataException)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.GARBAGE_ARGS);
            }

            using HostStatusScope hostStatus = HostStatusScope.Enter();
            TResult result;
            try
            {
                result = await HandleCoreAsync(arguments, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException || exception is System.IO.IOException)
            {
                // A host file-system error the handler did not map itself (no permission, an I/O failure, a path that
                // vanished) is an NFSv3 status, not SYSTEM_ERR (RFC 1813 Section 2.6).
                return CreateHostFailureReply(request.Header.xid, hostStatus, exception);
            }

            RpcMessageEnvelope reply = Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(request.Header.xid, result, WriteResult);
            if (hostStatus.Kind == HostStatusKind.None)
            {
                return reply;
            }

            // Every NFSv3 result begins with its status, and every status but NFS3_OK has the same body, so the status the
            // host chose can take the place of the one the handler mapped.
            byte[] payload = reply.ProcedurePayload.ToArray();
            nfsstat3 mapped = (nfsstat3)BinaryPrimitives.ReadInt32BigEndian(payload);
            BinaryPrimitives.WriteInt32BigEndian(payload, (int)Resolve(hostStatus, mapped));
            return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.SUCCESS, procedurePayload: payload);
        }

        private static nfsstat3 Resolve(HostStatusScope hostStatus, nfsstat3 mapped)
        {
            ReadOnlySpan<nfsstat3> refusals = stackalloc nfsstat3[] { nfsstat3.NFS3ERR_ACCES };
            return hostStatus.Resolve(mapped, nfsstat3.NFS3_OK, nfsstat3.NFS3ERR_JUKEBOX, nfsstat3.NFS3ERR_PERM, refusals);
        }

        private RpcMessageEnvelope CreateHostFailureReply(uint xid, HostStatusScope hostStatus, Exception exception)
        {
            nfsstat3 status = exception switch
            {
                UnauthorizedAccessException => nfsstat3.NFS3ERR_ACCES,
                System.IO.FileNotFoundException => nfsstat3.NFS3ERR_STALE,
                System.IO.DirectoryNotFoundException => nfsstat3.NFS3ERR_STALE,
                _ => nfsstat3.NFS3ERR_IO,
            };

            // Every NFSv3 result's failure arm is attributes the server may omit: post_op_attr (one FALSE word) or
            // wcc_data (two), so the status and that many FALSE words are a valid encoding (RFC 1813 Section 3.3).
            XdrWriter writer = new XdrWriter();
            writer.WriteInt32((int)Resolve(hostStatus, status));
            for (int index = 0; index < GetFailureBodyWordCount(ProcedureNumber); index++)
            {
                writer.WriteUInt32(0U);
            }

            return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.SUCCESS, procedurePayload: writer.ToArray());
        }

        private static int GetFailureBodyWordCount(uint procedureNumber)
        {
            switch (procedureNumber)
            {
                case 1U:
                    // GETATTR3res: void.
                    return 0;
                case 2U:
                case 7U:
                case 8U:
                case 9U:
                case 10U:
                case 11U:
                case 12U:
                case 13U:
                case 21U:
                    // SETATTR, WRITE, CREATE, MKDIR, SYMLINK, MKNOD, REMOVE, RMDIR, COMMIT: wcc_data.
                    return 2;
                case 14U:
                    // RENAME3resfail: fromdir_wcc and todir_wcc.
                    return 4;
                case 15U:
                    // LINK3resfail: file_attributes and linkdir_wcc.
                    return 3;
                default:
                    // LOOKUP, ACCESS, READLINK, READ, READDIR, READDIRPLUS, FSSTAT, FSINFO, PATHCONF: post_op_attr.
                    return 1;
            }
        }

        protected abstract Task<TResult> HandleCoreAsync(TArguments arguments, CancellationToken cancellationToken);

        protected abstract void WriteResult(TResult result, XdrWriter writer);
    }
}
