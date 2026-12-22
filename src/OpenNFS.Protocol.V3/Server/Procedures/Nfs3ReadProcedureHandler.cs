namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    internal sealed class Nfs3ReadProcedureHandler : Nfs3ProcedureHandlerBase<READ3args, READ3res>
    {
        private readonly OpenNfsServer _server;

        internal Nfs3ReadProcedureHandler(OpenNfsServer server)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READ, READ3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
        }

        protected override async Task<READ3res> HandleCoreAsync(READ3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution resolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.file, cancellationToken).ConfigureAwait(false);

            if (resolution.Status != nfsstat3.NFS3_OK)
            {
                return new READ3res
                {
                    status = resolution.Status,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            if (resolution.PathInfo!.Kind == NfsPathKind.Directory)
            {
                return new READ3res
                {
                    status = nfsstat3.NFS3ERR_ISDIR,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            if (resolution.PathInfo.Kind != NfsPathKind.File)
            {
                return new READ3res
                {
                    status = nfsstat3.NFS3ERR_INVAL,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            ulong offset = arguments.offset?.Value?.Value ?? 0UL;
            uint count = arguments.count?.Value?.Value ?? 0U;

            if (await Nfs3GraceIoSupport.ShouldDeferAsync(
                _server, resolution.Target!, resolution.PathInfo, NfsStateIoKind.Read, offset, Math.Max(1UL, count), cancellationToken).ConfigureAwait(false))
            {
                return new READ3res
                {
                    status = nfsstat3.NFS3ERR_JUKEBOX,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            NfsReadFileResponse readResponse;
            try
            {
                readResponse =
                    await _server.Settings.InstrumentedFileSystem.ReadFileAsync(
                        new NfsReadFileRequest(
                            resolution.Target!.SourcePath,
                            offset,
                            count,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // RFC 1813 3.3.6 lists NFS3ERR_ACCES for READ; a permission failure is not a server fault.
                return CreateFailureResult(nfsstat3.NFS3ERR_ACCES, resolution.PostOperationAttributes);
            }
            catch (System.IO.FileNotFoundException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_STALE, resolution.PostOperationAttributes);
            }
            catch (System.IO.DirectoryNotFoundException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_STALE, resolution.PostOperationAttributes);
            }
            catch (System.IO.IOException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_IO, resolution.PostOperationAttributes);
            }

            if (!readResponse.Found)
            {
                return new READ3res
                {
                    status = nfsstat3.NFS3ERR_STALE,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
            }

            byte[] data = readResponse.Data.ToArray();
            return new READ3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new READ3resok
                {
                    file_attributes = resolution.PostOperationAttributes,
                    count = new count3
                    {
                        Value = Nfs3MetadataResolver.CreateUInt32((uint)data.Length),
                    },
                    eof = readResponse.EndOfFile,
                    data = data,
                },
            };
        }

        protected override void WriteResult(READ3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }

        private static READ3res CreateFailureResult(nfsstat3 status, post_op_attr fileAttributes)
        {
            return new READ3res
            {
                status = status,
                resfail = new READ3resfail
                {
                    file_attributes = fileAttributes,
                },
            };
        }
    }
}
