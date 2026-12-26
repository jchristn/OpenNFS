namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;

    internal sealed class Nfs3AccessProcedureHandler : Nfs3ProcedureHandlerBase<ACCESS3args, ACCESS3res>
    {
        private readonly OpenNfsServer _server;

        internal Nfs3AccessProcedureHandler(OpenNfsServer server)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_ACCESS, ACCESS3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
        }

        protected override async Task<ACCESS3res> HandleCoreAsync(ACCESS3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution resolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.@object, cancellationToken).ConfigureAwait(false);

            if (resolution.Status != nfsstat3.NFS3_OK)
            {
                return new ACCESS3res
                {
                    status = resolution.Status,
                    resfail = new ACCESS3resfail
                    {
                        obj_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            uint requestedAccess = arguments.access?.Value ?? 0;
            uint grantedAccess =
                requestedAccess & Nfs3MetadataResolver.GetSupportedAccessMask(resolution.PathInfo!.Kind);
            if (await Nfs3ReadOnlyExportSupport.IsReadOnlyAsync(_server, resolution.Target!, cancellationToken).ConfigureAwait(false))
            {
                // RFC 1813 3.3.4: ACCESS reports the rights the server will grant, and a read-only export refuses
                // every modifying operation with NFS3ERR_ROFS.
                grantedAccess &= ~(uint)(Nfs3Constants.ACCESS3_MODIFY | Nfs3Constants.ACCESS3_EXTEND | Nfs3Constants.ACCESS3_DELETE);
            }

            grantedAccess = (uint)await NfsHostExtensionCalls.GetGrantedRightsAsync(
                _server.Settings,
                resolution.Target!.SourcePath,
                resolution.PathInfo.Kind,
                (NfsAccessRights)grantedAccess,
                NfsAccessCheckReason.Access,
                cancellationToken).ConfigureAwait(false);

            return new ACCESS3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new ACCESS3resok
                {
                    obj_attributes = resolution.PostOperationAttributes,
                    access = Nfs3MetadataResolver.CreateUInt32(grantedAccess),
                },
            };
        }

        protected override void WriteResult(ACCESS3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }
    }
}
