namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    internal sealed class Nfs3WriteProcedureHandler : Nfs3ProcedureHandlerBase<WRITE3args, WRITE3res>
    {
        private readonly OpenNfsServer _server;
        private readonly Nfs3WriteStateTracker _writeState;

        internal Nfs3WriteProcedureHandler(OpenNfsServer server, Nfs3WriteStateTracker writeState)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_WRITE, WRITE3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(writeState);
            _server = server;
            _writeState = writeState;
        }

        protected override async Task<WRITE3res> HandleCoreAsync(WRITE3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution resolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.file, cancellationToken).ConfigureAwait(false);

            if (resolution.Status != nfsstat3.NFS3_OK)
            {
                return CreateFailureResult(
                    resolution.Status,
                    Nfs3MetadataResolver.CreateWeakCacheConsistencyData(null, null, null));
            }

            wcc_data currentWcc = Nfs3MetadataResolver.CreateWeakCacheConsistencyData(
                resolution.Target,
                resolution.PathInfo,
                resolution.PathInfo);

            if (await Nfs3ReadOnlyExportSupport.IsReadOnlyAsync(_server, resolution.Target!, cancellationToken).ConfigureAwait(false))
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_ROFS, currentWcc);
            }

            if (resolution.PathInfo!.Kind == NfsPathKind.Directory)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_ISDIR, currentWcc);
            }

            if (resolution.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_INVAL, currentWcc);
            }

            ulong offset = arguments.offset?.Value?.Value ?? 0UL;
            uint count = arguments.count?.Value?.Value ?? 0U;
            byte[] data = arguments.data ?? Array.Empty<byte>();
            if (count != data.Length)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_INVAL, currentWcc);
            }

            if (await Nfs3GraceIoSupport.ShouldDeferAsync(
                _server, resolution.Target!, resolution.PathInfo, NfsStateIoKind.Write, offset, Math.Max(1UL, count), cancellationToken).ConfigureAwait(false))
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_JUKEBOX, currentWcc);
            }

            // RFC 1813 3.3.7: the server may write fewer bytes than asked for and reports the count it wrote. Data past
            // wtmax (FSINFO) is not written.
            ReadOnlyMemory<byte> accepted = data.Length > _server.Settings.MaximumIoSize
                ? data.AsMemory(0, _server.Settings.MaximumIoSize)
                : data;
            NfsWriteFileResponse writeResponse;
            try
            {
                writeResponse =
                    await _server.Settings.InstrumentedFileSystem.WriteFileAsync(
                        new NfsWriteFileRequest(
                            resolution.Target!.SourcePath,
                            offset,
                            accepted,
                            Nfs3MetadataResolver.MapWriteStability(arguments.stable ?? stable_how.UNSTABLE),
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_ACCES, currentWcc);
            }
            catch (IOException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_IO, currentWcc);
            }
            catch (NotSupportedException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_INVAL, currentWcc);
            }
            catch (OverflowException)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_FBIG, currentWcc);
            }

            wcc_data resultWcc = Nfs3MetadataResolver.CreateWeakCacheConsistencyData(
                resolution.Target,
                resolution.PathInfo,
                writeResponse.PathInfo);

            if (!writeResponse.PathInfo.Exists)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_STALE, resultWcc);
            }

            if (writeResponse.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_ISDIR, resultWcc);
            }

            if (writeResponse.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateFailureResult(nfsstat3.NFS3ERR_INVAL, resultWcc);
            }

            return new WRITE3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new WRITE3resok
                {
                    file_wcc = resultWcc,
                    count = new count3
                    {
                        Value = Nfs3MetadataResolver.CreateUInt32(writeResponse.BytesWritten),
                    },
                    committed = Nfs3MetadataResolver.MapWriteStability(writeResponse.CommittedStability),
                    verf = Nfs3MetadataResolver.CreateWriteVerifier(_writeState.GetWriteVerifierBytes()),
                },
            };
        }

        protected override void WriteResult(WRITE3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }

        private static WRITE3res CreateFailureResult(nfsstat3 status, wcc_data weakCacheData)
        {
            return new WRITE3res
            {
                status = status,
                resfail = new WRITE3resfail
                {
                    file_wcc = weakCacheData,
                },
            };
        }
    }
}
