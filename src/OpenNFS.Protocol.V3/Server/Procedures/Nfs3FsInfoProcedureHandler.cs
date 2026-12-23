namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;

    internal sealed class Nfs3FsInfoProcedureHandler : Nfs3ProcedureHandlerBase<FSINFO3args, FSINFO3res>
    {
        private const uint DefaultTransferPreferred = 65536;
        private const uint DefaultTransferMultiple = 4096;
        private const uint DefaultDirectoryPreferred = 32768;

        private readonly OpenNfsServer _server;

        internal Nfs3FsInfoProcedureHandler(OpenNfsServer server)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_FSINFO, FSINFO3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
        }

        protected override async Task<FSINFO3res> HandleCoreAsync(FSINFO3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution resolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.fsroot, cancellationToken).ConfigureAwait(false);

            if (resolution.Status != nfsstat3.NFS3_OK)
            {
                return new FSINFO3res
                {
                    status = resolution.Status,
                    resfail = new FSINFO3resfail
                    {
                        obj_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            // RFC 1813 3.3.19: rtmax and wtmax are the largest READ and WRITE the server accepts; READ, WRITE and READDIR
            // enforce the same OpenNfsServerSettings.MaximumIoSize.
            uint transferMaximum = (uint)_server.Settings.MaximumIoSize;
            return new FSINFO3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new FSINFO3resok
                {
                    obj_attributes = resolution.PostOperationAttributes,
                    rtmax = Nfs3MetadataResolver.CreateUInt32(transferMaximum),
                    rtpref = Nfs3MetadataResolver.CreateUInt32(Math.Min(DefaultTransferPreferred, transferMaximum)),
                    rtmult = Nfs3MetadataResolver.CreateUInt32(DefaultTransferMultiple),
                    wtmax = Nfs3MetadataResolver.CreateUInt32(transferMaximum),
                    wtpref = Nfs3MetadataResolver.CreateUInt32(Math.Min(DefaultTransferPreferred, transferMaximum)),
                    wtmult = Nfs3MetadataResolver.CreateUInt32(DefaultTransferMultiple),
                    dtpref = Nfs3MetadataResolver.CreateUInt32(Math.Min(DefaultDirectoryPreferred, transferMaximum)),
                    maxfilesize = Nfs3MetadataResolver.CreateSize(ulong.MaxValue),
                    time_delta = Nfs3MetadataResolver.CreateTime(0, 0),
                    properties = Nfs3MetadataResolver.CreateUInt32((uint)(
                        Nfs3Constants.FSF3_LINK
                        | Nfs3Constants.FSF3_SYMLINK
                        | Nfs3Constants.FSF3_HOMOGENEOUS
                        | (_server.Capabilities.AttributeMutation is null ? 0UL : Nfs3Constants.FSF3_CANSETTIME))),
                },
            };
        }

        protected override void WriteResult(FSINFO3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }
    }
}
