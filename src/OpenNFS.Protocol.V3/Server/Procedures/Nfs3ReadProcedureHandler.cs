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
            // RFC 1813 3.3.6: the server may return fewer bytes than asked for. A count above rtmax (FSINFO) is clamped
            // before the host is called, so no buffer is ever sized by the client's count.
            uint count = Math.Min(arguments.count?.Value?.Value ?? 0U, (uint)_server.Settings.MaximumIoSize);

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
            catch (Exception exception) when (exception is UnauthorizedAccessException || exception is System.IO.IOException)
            {
                // A host error (no permission, an I/O failure, the file gone) is a READ3 status, not SYSTEM_ERR
                // (RFC 1813 Section 3.3.6 lists NFS3ERR_ACCES and NFS3ERR_IO).
                return new READ3res
                {
                    status = exception is UnauthorizedAccessException ? nfsstat3.NFS3ERR_ACCES
                        : exception is System.IO.FileNotFoundException || exception is System.IO.DirectoryNotFoundException ? nfsstat3.NFS3ERR_STALE
                        : nfsstat3.NFS3ERR_IO,
                    resfail = new READ3resfail
                    {
                        file_attributes = resolution.PostOperationAttributes,
                    },
                };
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

            ReadOnlyMemory<byte> returned = readResponse.Data;
            bool endOfFile = readResponse.EndOfFile;
            if (returned.Length > count)
            {
                // A host that returns more than was asked for must not push the reply past the advertised rtmax.
                returned = returned.Slice(0, (int)count);
                endOfFile = false;
            }

            byte[] data = returned.ToArray();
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
                    eof = endOfFile,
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
