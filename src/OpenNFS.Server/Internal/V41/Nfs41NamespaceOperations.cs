namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// CREATE, LINK, READLINK, REMOVE and RENAME (RFC 8881 Sections 18.4, 18.9, 18.24, 18.25 and 18.26).
    /// </summary>
    internal sealed class Nfs41NamespaceOperations
    {
        private readonly Nfs41OperationServices _Services;

        internal Nfs41NamespaceOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal async Task<nfs_resop4> CreateAsync(CREATE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41HandleResolution directoryResolution = await RefreshAsync(environment.State.CurrentHandle, cancellationToken).ConfigureAwait(false);
            if (directoryResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, directoryResolution.Status);
            }

            Nfs41ResolvedHandle directory = directoryResolution.Handle;
            if (directory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_NOTDIR);
            }

            if (arguments?.objtype?.type is null || arguments.createattrs is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_BADXDR);
            }

            nfs_ftype4 type = arguments.objtype.type.Value;
            NfsSpecialFileKind? specialFileKind = MapSpecialFileKind(type);
            if (type != nfs_ftype4.NF4DIR && type != nfs_ftype4.NF4LNK && (!specialFileKind.HasValue || !_Services.Host.HasSpecialFiles))
            {
                // RFC 8881 18.4.3 and 15.1.4.1: a regular file, a named attribute (created with OPEN), an undefined
                // type, or a special file the host cannot create is NFS4ERR_BADTYPE.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_BADTYPE);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(arguments.objname, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nameStatus);
            }

            string linkTarget = string.Empty;
            if (type == nfs_ftype4.NF4LNK)
            {
                nfsstat4 linkStatus = Nfs41OperationSupport.TryReadUtf8(arguments.objtype.linkdata?.Value, out linkTarget);
                if (linkStatus != nfsstat4.NFS4_OK)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, linkStatus);
                }

                if (linkTarget.Length == 0)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_INVAL);
                }
            }

            if (!Nfs41AttributeDecoder.TryDecodeSettable(
                arguments.createattrs,
                _Services.Host.Capabilities,
                null,
                out Nfs41SetAttributeUpdate? update,
                out nfsstat4 attributeStatus,
                environment.MinorVersion) || update is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, attributeStatus);
            }

            if (directory.Export.ReadOnly)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_ROFS);
            }

            Nfs41HandleResolution existing = await _Services.Handles.LookupChildAsync(directory, name, cancellationToken).ConfigureAwait(false);
            if (existing.Handle is not null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST);
            }

            NfsPathInfo before = directory.PathInfo;
            NfsPathInfo createdInfo;
            try
            {
                if (type == nfs_ftype4.NF4DIR)
                {
                    NfsCreatePathResponse created = await _Services.Host.CreatePathAsync(
                        directory.Target.SourcePath,
                        name,
                        NfsPathKind.Directory,
                        failIfExists: true,
                        cancellationToken).ConfigureAwait(false);
                    if (!created.CreatedNew)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST);
                    }

                    createdInfo = created.PathInfo;
                }
                else if (specialFileKind.HasValue)
                {
                    NfsCreatePathResponse special;
                    try
                    {
                        special = await _Services.Host.CreateSpecialFileAsync(
                            directory.Target.SourcePath,
                            name,
                            specialFileKind.Value,
                            arguments.objtype.devdata?.specdata1 ?? 0U,
                            arguments.objtype.devdata?.specdata2 ?? 0U,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (NotSupportedException)
                    {
                        // RFC 8881 15.1.4.1: the host cannot create this type, for example a device without privilege.
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_BADTYPE);
                    }

                    if (!special.CreatedNew)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST);
                    }

                    if (special.PathInfo.SpecialFileKind != specialFileKind)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_SERVERFAULT);
                    }

                    createdInfo = special.PathInfo;
                }
                else
                {
                    NfsCreateSymbolicLinkResponse link = await _Services.Host.CreateSymbolicLinkAsync(
                        directory.Target.SourcePath,
                        name,
                        linkTarget,
                        cancellationToken).ConfigureAwait(false);
                    if (!link.CreatedNew)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST);
                    }

                    createdInfo = link.PathInfo;
                }
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CREATE, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_NOENT));
            }

            Nfs41ResolvedHandle child = await _Services.Handles.CreateWithInfoAsync(
                directory.Export,
                new NfsFileHandleTarget(directory.Target.ExportPath, createdInfo.Path),
                createdInfo,
                cancellationToken).ConfigureAwait(false);

            IReadOnlyList<int> set = Array.Empty<int>();
            if (!update.IsEmpty && type != nfs_ftype4.NF4LNK)
            {
                Nfs41AttributeApplyResult applied = await Nfs41AttributeApplier.ApplyAsync(_Services.Host, child, update, cancellationToken).ConfigureAwait(false);
                set = applied.SetAttributeIds;
            }

            Nfs41HandleResolution refreshedChild = await _Services.Handles.RefreshAsync(child, cancellationToken).ConfigureAwait(false);
            Nfs41HandleResolution after = await _Services.Handles.RefreshAsync(directory, cancellationToken).ConfigureAwait(false);
            environment.State.SetCurrentHandle(refreshedChild.Handle ?? child);
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_CREATE,
                opcreate = new CREATE4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new CREATE4resok
                    {
                        cinfo = Nfs41OperationSupport.CreateChangeInfo(before, after.Handle?.PathInfo ?? before),
                        attrset = Nfs41AttributeEncoder.CreateBitmap(set),
                    },
                },
            };
        }

        private static NfsSpecialFileKind? MapSpecialFileKind(nfs_ftype4 type)
        {
            return type switch
            {
                nfs_ftype4.NF4FIFO => NfsSpecialFileKind.Fifo,
                nfs_ftype4.NF4SOCK => NfsSpecialFileKind.Socket,
                nfs_ftype4.NF4CHR => NfsSpecialFileKind.CharacterDevice,
                nfs_ftype4.NF4BLK => NfsSpecialFileKind.BlockDevice,
                _ => null,
            };
        }

        internal async Task<nfs_resop4> LinkAsync(LINK4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            if (environment.State.SavedHandle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            Nfs41HandleResolution directoryResolution = await RefreshAsync(environment.State.CurrentHandle, cancellationToken).ConfigureAwait(false);
            if (directoryResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, directoryResolution.Status);
            }

            Nfs41HandleResolution sourceResolution = await RefreshAsync(environment.State.SavedHandle, cancellationToken).ConfigureAwait(false);
            if (sourceResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, sourceResolution.Status);
            }

            Nfs41ResolvedHandle directory = directoryResolution.Handle;
            Nfs41ResolvedHandle source = sourceResolution.Handle;
            if (directory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_NOTDIR);
            }

            if (source.PathInfo.Kind == NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_ISDIR);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(arguments?.newname, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nameStatus);
            }

            if (!string.Equals(directory.Export.ExportPath, source.Export.ExportPath, StringComparison.Ordinal))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_XDEV);
            }

            if (directory.Export.ReadOnly)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_ROFS);
            }

            Nfs41HandleResolution existing = await _Services.Handles.LookupChildAsync(directory, name, cancellationToken).ConfigureAwait(false);
            if (existing.Handle is not null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_EXIST);
            }

            NfsPathInfo before = directory.PathInfo;
            try
            {
                await _Services.Host.CreateHardLinkAsync(
                    source.Target.SourcePath,
                    directory.Target.SourcePath,
                    name,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LINK, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }

            Nfs41HandleResolution after = await _Services.Handles.RefreshAsync(directory, cancellationToken).ConfigureAwait(false);
            if (after.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(after.Handle);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_LINK,
                oplink = new LINK4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new LINK4resok { cinfo = Nfs41OperationSupport.CreateChangeInfo(before, after.Handle?.PathInfo ?? before) },
                },
            };
        }

        internal async Task<nfs_resop4> ReadLinkAsync(Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution resolution = await RefreshAsync(environment.State.CurrentHandle, environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READLINK, resolution.Status);
            }

            if (resolution.Handle.PathInfo.Kind != NfsPathKind.SymbolicLink)
            {
                // RFC 8881 18.24.3: READLINK of anything but a symbolic link is NFS4ERR_INVAL.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READLINK, nfsstat4.NFS4ERR_INVAL);
            }

            string target;
            try
            {
                NfsReadSymbolicLinkResponse link = await _Services.Host.ReadSymbolicLinkAsync(
                    resolution.Handle.Target.SourcePath,
                    environment.CancellationToken).ConfigureAwait(false);
                target = link.TargetPath;
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READLINK, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_READLINK,
                opreadlink = new READLINK4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new READLINK4resok { link = new linktext4 { Value = Nfs41OperationSupport.CreateUtf8(target) } },
                },
            };
        }

        internal async Task<nfs_resop4> RemoveAsync(REMOVE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41HandleResolution directoryResolution = await RefreshAsync(environment.State.CurrentHandle, cancellationToken).ConfigureAwait(false);
            if (directoryResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, directoryResolution.Status);
            }

            Nfs41ResolvedHandle directory = directoryResolution.Handle;
            if (directory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOTDIR);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(arguments?.target, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, nameStatus == nfsstat4.NFS4ERR_BADNAME ? nfsstat4.NFS4ERR_NOENT : nameStatus);
            }

            if (directory.Export.ReadOnly)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_ROFS);
            }

            Nfs41HandleResolution target = await _Services.Handles.LookupChildAsync(directory, name, cancellationToken).ConfigureAwait(false);
            if (target.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, target.Status);
            }

            NfsPathKind kind = target.Handle.PathInfo.Kind;
            try
            {
                if (kind == NfsPathKind.Directory)
                {
                    bool empty = await _Services.Host.IsDirectoryEmptyAsync(target.Handle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
                    if (!empty)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOTEMPTY);
                    }
                }

                await _Services.Host.DeletePathAsync(directory.Target.SourcePath, name, kind, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_REMOVE, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_NOENT));
            }

            NfsPathInfo before = directory.PathInfo;
            Nfs41HandleResolution after = await _Services.Handles.RefreshAsync(directory, cancellationToken).ConfigureAwait(false);
            if (after.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(after.Handle);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_REMOVE,
                opremove = new REMOVE4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new REMOVE4resok { cinfo = Nfs41OperationSupport.CreateChangeInfo(before, after.Handle?.PathInfo ?? before) },
                },
            };
        }

        internal async Task<nfs_resop4> RenameAsync(RENAME4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            if (environment.State.SavedHandle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            Nfs41HandleResolution targetDirectoryResolution = await RefreshAsync(environment.State.CurrentHandle, cancellationToken).ConfigureAwait(false);
            if (targetDirectoryResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, targetDirectoryResolution.Status);
            }

            Nfs41HandleResolution sourceDirectoryResolution = await RefreshAsync(environment.State.SavedHandle, cancellationToken).ConfigureAwait(false);
            if (sourceDirectoryResolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, sourceDirectoryResolution.Status);
            }

            Nfs41ResolvedHandle sourceDirectory = sourceDirectoryResolution.Handle;
            Nfs41ResolvedHandle targetDirectory = targetDirectoryResolution.Handle;
            if (sourceDirectory.PathInfo.Kind != NfsPathKind.Directory || targetDirectory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_NOTDIR);
            }

            nfsstat4 oldStatus = Nfs41OperationSupport.TryReadComponent(arguments?.oldname, out string oldName);
            if (oldStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, oldStatus == nfsstat4.NFS4ERR_BADNAME ? nfsstat4.NFS4ERR_NOENT : oldStatus);
            }

            nfsstat4 newStatus = Nfs41OperationSupport.TryReadComponent(arguments?.newname, out string newName);
            if (newStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, newStatus);
            }

            if (!string.Equals(sourceDirectory.Export.ExportPath, targetDirectory.Export.ExportPath, StringComparison.Ordinal))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_XDEV);
            }

            if (targetDirectory.Export.ReadOnly)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_ROFS);
            }

            Nfs41HandleResolution source = await _Services.Handles.LookupChildAsync(sourceDirectory, oldName, cancellationToken).ConfigureAwait(false);
            if (source.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, source.Status);
            }

            NfsPathKind sourceKind = source.Handle.PathInfo.Kind;
            Nfs41HandleResolution destination = await _Services.Handles.LookupChildAsync(targetDirectory, newName, cancellationToken).ConfigureAwait(false);
            NfsPathInfo sourceBefore = sourceDirectory.PathInfo;
            NfsPathInfo targetBefore = targetDirectory.PathInfo;
            if (destination.Handle is not null)
            {
                if (_Services.Handles.IsSameObject(destination.Handle, source.Handle))
                {
                    // RFC 8881 18.26.3: renaming an object onto itself performs no action.
                    return CreateRenameResult(sourceBefore, sourceBefore, targetBefore, targetBefore);
                }

                bool sourceIsDirectory = sourceKind == NfsPathKind.Directory;
                bool destinationIsDirectory = destination.Handle.PathInfo.Kind == NfsPathKind.Directory;
                if (sourceIsDirectory != destinationIsDirectory)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_EXIST);
                }

                if (destinationIsDirectory)
                {
                    bool empty = await _Services.Host.IsDirectoryEmptyAsync(destination.Handle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
                    if (!empty)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_EXIST);
                    }
                }
            }

            if (sourceKind == NfsPathKind.Directory
                && await _Services.Handles.IsSameOrBeneathAsync(targetDirectory, source.Handle, cancellationToken).ConfigureAwait(false))
            {
                // A directory cannot be moved beneath itself.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_INVAL);
            }

            try
            {
                await _Services.Host.RenamePathAsync(
                    sourceDirectory.Target.SourcePath,
                    oldName,
                    targetDirectory.Target.SourcePath,
                    newName,
                    sourceKind,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RENAME, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_NOENT));
            }

            Nfs41HandleResolution sourceAfter = await _Services.Handles.RefreshAsync(sourceDirectory, cancellationToken).ConfigureAwait(false);
            Nfs41HandleResolution targetAfter = await _Services.Handles.RefreshAsync(targetDirectory, cancellationToken).ConfigureAwait(false);
            if (targetAfter.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(targetAfter.Handle);
            }

            return CreateRenameResult(
                sourceBefore,
                sourceAfter.Handle?.PathInfo ?? sourceBefore,
                targetBefore,
                targetAfter.Handle?.PathInfo ?? targetBefore);
        }

        private static nfs_resop4 CreateRenameResult(NfsPathInfo sourceBefore, NfsPathInfo sourceAfter, NfsPathInfo targetBefore, NfsPathInfo targetAfter)
        {
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_RENAME,
                oprename = new RENAME4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new RENAME4resok
                    {
                        source_cinfo = Nfs41OperationSupport.CreateChangeInfo(sourceBefore, sourceAfter),
                        target_cinfo = Nfs41OperationSupport.CreateChangeInfo(targetBefore, targetAfter),
                    },
                },
            };
        }

        private async Task<Nfs41HandleResolution> RefreshAsync(Nfs41ResolvedHandle? handle, CancellationToken cancellationToken)
        {
            if (handle is null)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            return await _Services.Handles.RefreshAsync(handle, cancellationToken).ConfigureAwait(false);
        }
    }
}
