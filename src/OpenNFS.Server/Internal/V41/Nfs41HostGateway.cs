namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// The single place where the NFSv4.1 server calls into the host: the file system, the filehandle
    /// provider, the export provider, and the optional capabilities. Every method builds the host request
    /// from protocol values so per-request host context can be threaded through in one place.
    /// </summary>
    internal sealed class Nfs41HostGateway
    {
        private readonly OpenNfsServer _Server;

        internal Nfs41HostGateway(OpenNfsServer server)
        {
            ArgumentNullException.ThrowIfNull(server);
            _Server = server;
        }

        internal OpenNfsServer Server => _Server;

        internal NfsServerCapabilities Capabilities => _Server.Capabilities;

        internal Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken)
        {
            return _Server.GetExportsAsync(cancellationToken);
        }

        internal Task<NfsFileHandle> CreateFileHandleAsync(NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            return _Server.CreateFileHandleAsync(target, cancellationToken);
        }

        internal async Task<NfsFileHandleResolution> ResolveFileHandleAsync(byte[] fileHandleBytes, CancellationToken cancellationToken)
        {
            NfsResolveFileHandleResponse response = await _Server.ResolveFileHandleAsync(
                new NfsResolveFileHandleRequest(new NfsFileHandle(fileHandleBytes), cancellationToken)).ConfigureAwait(false);
            return response.Resolution;
        }

        internal async Task<NfsPathInfo> GetPathInfoAsync(string sourcePath, CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse response = await _Server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                new NfsGetPathInfoRequest(sourcePath, cancellationToken)).ConfigureAwait(false);
            return response.PathInfo;
        }

        internal async Task<NfsPathInfo> LookupPathAsync(string directorySourcePath, string entryName, CancellationToken cancellationToken)
        {
            NfsLookupPathResponse response = await _Server.Settings.InstrumentedFileSystem.LookupPathAsync(
                new NfsLookupPathRequest(directorySourcePath, entryName, cancellationToken)).ConfigureAwait(false);
            return response.PathInfo;
        }

        internal async Task<IReadOnlyList<NfsDirectoryEntryInfo>> ReadDirectoryAsync(string directorySourcePath, CancellationToken cancellationToken)
        {
            NfsReadDirectoryResponse response = await _Server.Settings.InstrumentedFileSystem.ReadDirectoryAsync(
                new NfsReadDirectoryRequest(directorySourcePath, cancellationToken)).ConfigureAwait(false);
            return response.Entries;
        }

        internal Task<NfsReadFileResponse> ReadFileAsync(string sourcePath, ulong offset, uint count, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.ReadFileAsync(
                new NfsReadFileRequest(sourcePath, offset, count, cancellationToken));
        }

        internal Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(string sourcePath, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.ReadSymbolicLinkAsync(
                new NfsReadSymbolicLinkRequest(sourcePath, cancellationToken));
        }

        internal Task<NfsWriteFileResponse> WriteFileAsync(
            string sourcePath,
            ulong offset,
            ReadOnlyMemory<byte> data,
            NfsWriteStability stability,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.WriteFileAsync(
                new NfsWriteFileRequest(sourcePath, offset, data, stability, cancellationToken));
        }

        internal Task<NfsCommitFileResponse> CommitFileAsync(string sourcePath, ulong offset, uint count, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CommitFileAsync(
                new NfsCommitFileRequest(sourcePath, offset, count, cancellationToken));
        }

        internal Task<NfsCreatePathResponse> CreatePathAsync(
            string parentDirectorySourcePath,
            string entryName,
            NfsPathKind pathKind,
            bool failIfExists,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreatePathAsync(
                new NfsCreatePathRequest(parentDirectorySourcePath, entryName, pathKind, failIfExists, cancellationToken));
        }

        internal Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(
            string parentDirectorySourcePath,
            string entryName,
            string targetPath,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreateSymbolicLinkAsync(
                new NfsCreateSymbolicLinkRequest(parentDirectorySourcePath, entryName, targetPath, failIfExists: true, cancellationToken));
        }

        internal Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(
            string sourcePath,
            string destinationParentDirectorySourcePath,
            string destinationEntryName,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreateHardLinkAsync(
                new NfsCreateHardLinkRequest(sourcePath, destinationParentDirectorySourcePath, destinationEntryName, cancellationToken));
        }

        internal Task<NfsDeletePathResponse> DeletePathAsync(
            string parentDirectorySourcePath,
            string entryName,
            NfsPathKind pathKind,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.DeletePathAsync(
                new NfsDeletePathRequest(parentDirectorySourcePath, entryName, pathKind, cancellationToken));
        }

        internal Task<NfsRenamePathResponse> RenamePathAsync(
            string sourceParentDirectorySourcePath,
            string sourceEntryName,
            string destinationParentDirectorySourcePath,
            string destinationEntryName,
            NfsPathKind sourcePathKind,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.RenamePathAsync(
                new NfsRenamePathRequest(
                    sourceParentDirectorySourcePath,
                    sourceEntryName,
                    destinationParentDirectorySourcePath,
                    destinationEntryName,
                    sourcePathKind,
                    replaceExistingDestination: true,
                    cancellationToken));
        }

        internal Task<NfsSetAttributesResponse> SetAttributesAsync(
            string sourcePath,
            NfsPathKind pathKind,
            ulong? size,
            uint? mode,
            DateTimeOffset? accessTimeUtc,
            DateTimeOffset? modificationTimeUtc,
            CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedAttributeMutation is null)
            {
                throw new NotSupportedException("The host does not provide the attribute-mutation capability.");
            }

            return _Server.Capabilities.TrackedAttributeMutation.SetAttributesAsync(
                new NfsSetAttributesRequest(
                    sourcePath,
                    pathKind,
                    size: size,
                    mode: mode,
                    accessTimeUtc: accessTimeUtc,
                    modificationTimeUtc: modificationTimeUtc,
                    cancellationToken: cancellationToken));
        }

        internal Task<NfsGetIdentityResponse> GetIdentityAsync(string sourcePath, NfsPathKind pathKind, CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedIdMapper is null)
            {
                throw new NotSupportedException("The host does not provide the identity-mapping capability.");
            }

            return _Server.Capabilities.TrackedIdMapper.GetIdentityAsync(
                new NfsGetIdentityRequest(sourcePath, pathKind, cancellationToken));
        }

        internal Task<NfsSetIdentityResponse> SetIdentityAsync(
            string sourcePath,
            NfsPathKind pathKind,
            string? owner,
            string? ownerGroup,
            CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedIdMapper is null)
            {
                throw new NotSupportedException("The host does not provide the identity-mapping capability.");
            }

            return _Server.Capabilities.TrackedIdMapper.SetIdentityAsync(
                new NfsSetIdentityRequest(sourcePath, pathKind, owner, ownerGroup, cancellationToken));
        }

        internal Task<NfsGetAclResponse> GetAclAsync(string sourcePath, NfsPathKind pathKind, CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedAcls is null)
            {
                throw new NotSupportedException("The host does not provide the ACL capability.");
            }

            return _Server.Capabilities.TrackedAcls.GetAclAsync(
                new NfsGetAclRequest(sourcePath, pathKind, cancellationToken));
        }

        internal Task<NfsSetAclResponse> SetAclAsync(
            string sourcePath,
            NfsPathKind pathKind,
            IReadOnlyList<NfsAclEntry> entries,
            CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedAcls is null)
            {
                throw new NotSupportedException("The host does not provide the ACL capability.");
            }

            return _Server.Capabilities.TrackedAcls.SetAclAsync(
                new NfsSetAclRequest(sourcePath, pathKind, entries, cancellationToken));
        }

        internal bool HasLocking => _Server.Capabilities.TrackedLocking is not null;

        internal Task<NfsLockResponse> ProcessLockAsync(
            NfsLockOperation operation,
            NfsFileHandleTarget target,
            NfsLockOwner owner,
            NfsLockRange range,
            bool exclusive,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(range);
            if (_Server.Capabilities.TrackedLocking is null)
            {
                throw new NotSupportedException("The host does not provide the locking capability.");
            }

            return _Server.Capabilities.TrackedLocking.ProcessLockAsync(
                new NfsLockRequest(operation, target, owner, range, exclusive, block: false, reclaim, state: 0, cancellationToken));
        }
    }
}
