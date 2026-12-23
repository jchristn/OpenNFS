namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    internal sealed class Nfs3LookupProcedureHandler : Nfs3ProcedureHandlerBase<LOOKUP3args, LOOKUP3res>
    {
        private readonly OpenNfsServer _server;

        internal Nfs3LookupProcedureHandler(OpenNfsServer server)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_LOOKUP, LOOKUP3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
        }

        protected override async Task<LOOKUP3res> HandleCoreAsync(LOOKUP3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution directoryResolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.what?.dir, cancellationToken).ConfigureAwait(false);

            if (directoryResolution.Status != nfsstat3.NFS3_OK)
            {
                return new LOOKUP3res
                {
                    status = directoryResolution.Status,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            if (directoryResolution.PathInfo!.Kind != NfsPathKind.Directory)
            {
                return new LOOKUP3res
                {
                    status = nfsstat3.NFS3ERR_NOTDIR,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            string entryName = arguments.what?.name?.Value ?? string.Empty;
            if (entryName.Length < 1)
            {
                return new LOOKUP3res
                {
                    status = nfsstat3.NFS3ERR_NOENT,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            if (Nfs3NameSupport.IsTooLong(entryName))
            {
                return new LOOKUP3res
                {
                    status = nfsstat3.NFS3ERR_NAMETOOLONG,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            NfsPathInfo childPathInfo;
            if (entryName == ".")
            {
                // RFC 1813 3.3.3: "." names the directory itself; the server must handle it even when the host file
                // system has no such entry.
                childPathInfo = directoryResolution.PathInfo!;
            }
            else if (entryName == "..")
            {
                // ".." of the export root is the root itself, as on a local file system; below it, opaque identifiers
                // ask the host for the parent and path identities take the containing directory.
                childPathInfo = await ResolveDotEntryAsync(directoryResolution, entryName, cancellationToken).ConfigureAwait(false);
            }
            else if (entryName == "." || entryName == "..")
            {
                // RFC 1813 3.3.3: "." is the directory and ".." its parent. The parent is taken from the path, never by
                // asking the host for a ".." entry, and stays inside the export: the export root is its own parent.
                childPathInfo = await ResolvePathDotEntryAsync(directoryResolution, entryName, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                NfsLookupPathResponse lookupResponse;
                try
                {
                    lookupResponse =
                        await _server.Settings.InstrumentedFileSystem.LookupPathAsync(
                            new NfsLookupPathRequest(
                                directoryResolution.Target!.SourcePath,
                                entryName,
                                cancellationToken)).ConfigureAwait(false);
                }
                catch (UnauthorizedAccessException)
                {
                    // RFC 1813 3.3.3: a directory that may not be searched (mode 000) is NFS3ERR_ACCES.
                    return new LOOKUP3res
                    {
                        status = nfsstat3.NFS3ERR_ACCES,
                        resfail = new LOOKUP3resfail
                        {
                            dir_attributes = directoryResolution.PostOperationAttributes,
                        },
                    };
                }

                childPathInfo = lookupResponse.PathInfo;
            }

            if (!childPathInfo.Exists)
            {
                return new LOOKUP3res
                {
                    status = nfsstat3.NFS3ERR_NOENT,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            if (childPathInfo.Kind == NfsPathKind.Other)
            {
                return new LOOKUP3res
                {
                    status = nfsstat3.NFS3ERR_NOTSUPP,
                    resfail = new LOOKUP3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            NfsFileHandleTarget childTarget = new NfsFileHandleTarget(
                directoryResolution.Target!.ExportPath,
                childPathInfo.Path,
                childPathInfo.Identity);
            NfsFileHandle childFileHandle =
                await _server.CreateFileHandleAsync(childTarget, cancellationToken).ConfigureAwait(false);
            fattr3 childAttributes = Nfs3MetadataResolver.CreateAttributes(childTarget, childPathInfo);

            return new LOOKUP3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new LOOKUP3resok
                {
                    @object = new nfs_fh3
                    {
                        data = childFileHandle.ToArray(),
                    },
                    obj_attributes = new post_op_attr
                    {
                        attributes_follow = true,
                        attributes = childAttributes,
                    },
                    dir_attributes = directoryResolution.PostOperationAttributes,
                },
            };
        }

        private async Task<NfsPathInfo> ResolveDotEntryAsync(
            Nfs3ObjectResolution directoryResolution,
            string entryName,
            CancellationToken cancellationToken)
        {
            NfsFileHandleTarget directoryTarget = directoryResolution.Target!;
            NfsPathInfo directoryPathInfo = directoryResolution.PathInfo!;
            if (entryName == ".")
            {
                return directoryPathInfo;
            }

            OpenNfsExportDefinition? export =
                await NfsNamespaceSupport.FindExportAsync(_server, directoryTarget.ExportPath, cancellationToken).ConfigureAwait(false);
            if (export is null)
            {
                return new NfsPathInfo(directoryTarget.SourcePath, NfsPathKind.Missing);
            }

            if (NfsObjectIdentitySupport.IsSameObject(directoryTarget.SourcePath, export.SourcePath))
            {
                return directoryPathInfo;
            }

            if (!_server.Settings.UsesOpaqueIdentity)
            {
                // Path identity: ".." is the containing host directory, which is inside the export because the export
                // root was handled above (RFC 1813 3.3.3: ".." is an alias for the parent directory).
                string? parentPath = System.IO.Path.GetDirectoryName(
                    directoryTarget.SourcePath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(parentPath))
                {
                    return directoryPathInfo;
                }

                return await Nfs3DirectoryMutationSupport.GetPathInfoAsync(_server, parentPath, cancellationToken).ConfigureAwait(false);
            }

            NfsGetParentResponse parentResponse =
                await _server.Settings.InstrumentedObjectIdentity!.GetParentAsync(
                    new NfsGetParentRequest(
                        export.ExportPath,
                        export.SourcePath,
                        directoryTarget.SourcePath,
                        cancellationToken)).ConfigureAwait(false);
            return parentResponse.Parent ?? new NfsPathInfo(directoryTarget.SourcePath, NfsPathKind.Missing);
        }

        private async Task<NfsPathInfo> ResolvePathDotEntryAsync(
            Nfs3ObjectResolution directoryResolution,
            string entryName,
            CancellationToken cancellationToken)
        {
            NfsFileHandleTarget directoryTarget = directoryResolution.Target!;
            NfsPathInfo directoryPathInfo = directoryResolution.PathInfo!;
            if (entryName == ".")
            {
                return directoryPathInfo;
            }

            OpenNfsExportDefinition? export =
                await NfsNamespaceSupport.FindExportAsync(_server, directoryTarget.ExportPath, cancellationToken).ConfigureAwait(false);
            if (export is null || !NfsExportConfinement.IsLexicallyInside(directoryTarget.SourcePath, export.SourcePath))
            {
                return new NfsPathInfo(directoryTarget.SourcePath, NfsPathKind.Missing);
            }

            string? parent = NfsSourcePath.GetDirectoryName(directoryTarget.SourcePath);
            if (parent is null || !NfsExportConfinement.IsLexicallyInside(parent, export.SourcePath))
            {
                // The export root.
                return directoryPathInfo;
            }

            NfsGetPathInfoResponse parentResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(parent, cancellationToken)).ConfigureAwait(false);
            return parentResponse.PathInfo;
        }

        protected override void WriteResult(LOOKUP3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }
    }
}
