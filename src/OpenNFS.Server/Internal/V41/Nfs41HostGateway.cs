namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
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

        /// <summary>
        /// Gets a value indicating whether the host declared opaque source identifiers (INfsObjectIdentity): the server
        /// must then never split, combine or prefix-compare them.
        /// </summary>
        internal bool HasObjectIdentity => _Server.Settings.InstrumentedObjectIdentity is not null;

        internal bool HasDirectoryPaging => _Server.Settings.InstrumentedDirectoryPaging is not null;

        /// <summary>
        /// Gets the caller of the COMPOUND being executed (RPC credential, transport, session and client ID).
        /// The service enters it per COMPOUND and the executor adds the session after SEQUENCE.
        /// </summary>
        private static NfsCallerContext? Caller => NfsCallerContextScope.Current;

        internal Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken)
        {
            return _Server.GetExportsAsync(cancellationToken);
        }

        internal Task<NfsFileHandle> CreateFileHandleAsync(NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            return CreateFileHandleCoreAsync(target, cancellationToken);
        }

        internal async Task<NfsFileHandleResolution> ResolveFileHandleAsync(byte[] fileHandleBytes, CancellationToken cancellationToken)
        {
            NfsResolveFileHandleResponse response = await _Server.ResolveFileHandleAsync(
                new NfsResolveFileHandleRequest(new NfsFileHandle(fileHandleBytes), cancellationToken, Caller)).ConfigureAwait(false);
            return response.Resolution;
        }

        internal async Task<NfsPathInfo> GetPathInfoAsync(string sourcePath, CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse response = await _Server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                new NfsGetPathInfoRequest(sourcePath, cancellationToken, Caller)).ConfigureAwait(false);
            return response.PathInfo;
        }

        internal async Task<NfsPathInfo> LookupPathAsync(string directorySourcePath, string entryName, CancellationToken cancellationToken)
        {
            NfsLookupPathResponse response;
            try
            {
                response = await _Server.Settings.InstrumentedFileSystem.LookupPathAsync(
                    new NfsLookupPathRequest(directorySourcePath, entryName, cancellationToken, Caller)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException exception) when (exception is not NfsNotPermittedException)
            {
                // A directory the host may not search (mode 000) is reported as a missing entry, as before the host
                // distinguished the two.
                return new NfsPathInfo(NfsSourcePath.Combine(directorySourcePath, entryName), NfsPathKind.Missing);
            }

            return response.PathInfo;
        }

        internal async Task<IReadOnlyList<NfsDirectoryEntryInfo>> ReadDirectoryAsync(string directorySourcePath, CancellationToken cancellationToken)
        {
            NfsReadDirectoryResponse response = await _Server.Settings.InstrumentedFileSystem.ReadDirectoryAsync(
                new NfsReadDirectoryRequest(directorySourcePath, cancellationToken, Caller)).ConfigureAwait(false);
            return response.Entries;
        }

        internal Task<NfsReadFileResponse> ReadFileAsync(string sourcePath, ulong offset, uint count, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.ReadFileAsync(
                new NfsReadFileRequest(sourcePath, offset, count, cancellationToken, Caller));
        }

        internal Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(string sourcePath, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.ReadSymbolicLinkAsync(
                new NfsReadSymbolicLinkRequest(sourcePath, cancellationToken, Caller));
        }

        internal Task<NfsWriteFileResponse> WriteFileAsync(
            string sourcePath,
            ulong offset,
            ReadOnlyMemory<byte> data,
            NfsWriteStability stability,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.WriteFileAsync(
                new NfsWriteFileRequest(sourcePath, offset, data, stability, cancellationToken, Caller));
        }

        internal Task<NfsCommitFileResponse> CommitFileAsync(string sourcePath, ulong offset, uint count, CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CommitFileAsync(
                new NfsCommitFileRequest(sourcePath, offset, count, cancellationToken, Caller));
        }

        internal Task<NfsCreatePathResponse> CreatePathAsync(
            string parentDirectorySourcePath,
            string entryName,
            NfsPathKind pathKind,
            bool failIfExists,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreatePathAsync(
                new NfsCreatePathRequest(parentDirectorySourcePath, entryName, pathKind, failIfExists, cancellationToken, Caller));
        }

        internal Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(
            string parentDirectorySourcePath,
            string entryName,
            string targetPath,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreateSymbolicLinkAsync(
                new NfsCreateSymbolicLinkRequest(parentDirectorySourcePath, entryName, targetPath, failIfExists: true, cancellationToken, Caller));
        }

        /// <summary>
        /// Gets the server settings.
        /// </summary>
        internal OpenNfsServerSettings Settings => _Server.Settings;

        /// <summary>
        /// Gets a value indicating whether the host creates named pipes, sockets and devices (INfsSpecialFiles).
        /// </summary>
        internal bool HasSpecialFiles => _Server.Settings.SpecialFiles is not null;

        internal Task<NfsCreatePathResponse> CreateSpecialFileAsync(
            string parentDirectorySourcePath,
            string entryName,
            NfsSpecialFileKind specialFileKind,
            uint deviceMajor,
            uint deviceMinor,
            CancellationToken cancellationToken)
        {
            INfsSpecialFiles? specialFiles = _Server.Settings.SpecialFiles;
            if (specialFiles is null)
            {
                throw new NotSupportedException("The host does not create special files.");
            }

            return NfsHostExtensionCalls.CreateSpecialFileAsync(
                specialFiles,
                new NfsCreateSpecialFileRequest(parentDirectorySourcePath, entryName, specialFileKind, deviceMajor, deviceMinor, cancellationToken));
        }

        internal Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(
            string sourcePath,
            string destinationParentDirectorySourcePath,
            string destinationEntryName,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.CreateHardLinkAsync(
                new NfsCreateHardLinkRequest(sourcePath, destinationParentDirectorySourcePath, destinationEntryName, cancellationToken, Caller));
        }

        internal Task<NfsDeletePathResponse> DeletePathAsync(
            string parentDirectorySourcePath,
            string entryName,
            NfsPathKind pathKind,
            CancellationToken cancellationToken)
        {
            return _Server.Settings.InstrumentedFileSystem.DeletePathAsync(
                new NfsDeletePathRequest(parentDirectorySourcePath, entryName, pathKind, cancellationToken, Caller));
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
                    cancellationToken, Caller));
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
                    size,
                    mode,
                    null,
                    null,
                    accessTimeUtc,
                    modificationTimeUtc,
                    cancellationToken,
                    Caller));
        }

        internal Task<NfsGetIdentityResponse> GetIdentityAsync(string sourcePath, NfsPathKind pathKind, CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedIdMapper is null)
            {
                throw new NotSupportedException("The host does not provide the identity-mapping capability.");
            }

            return _Server.Capabilities.TrackedIdMapper.GetIdentityAsync(
                new NfsGetIdentityRequest(sourcePath, pathKind, cancellationToken, Caller));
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
                new NfsSetIdentityRequest(sourcePath, pathKind, owner, ownerGroup, cancellationToken, Caller));
        }

        internal Task<NfsGetAclResponse> GetAclAsync(string sourcePath, NfsPathKind pathKind, CancellationToken cancellationToken)
        {
            if (_Server.Capabilities.TrackedAcls is null)
            {
                throw new NotSupportedException("The host does not provide the ACL capability.");
            }

            return _Server.Capabilities.TrackedAcls.GetAclAsync(
                new NfsGetAclRequest(sourcePath, pathKind, cancellationToken, Caller));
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
                new NfsSetAclRequest(sourcePath, pathKind, entries, cancellationToken, Caller));
        }

        internal async Task<NfsPathInfo?> GetParentAsync(OpenNfsExportDefinition export, string sourcePath, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(export);
            INfsObjectIdentity identity = RequireObjectIdentity();
            NfsGetParentResponse response = await identity.GetParentAsync(
                new NfsGetParentRequest(export.ExportPath, export.SourcePath, sourcePath, cancellationToken, Caller)).ConfigureAwait(false);
            return response.Parent;
        }

        internal async Task<bool> CheckExportMembershipAsync(OpenNfsExportDefinition export, string sourcePath, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(export);
            INfsObjectIdentity identity = RequireObjectIdentity();
            NfsCheckExportMembershipResponse response = await identity.CheckExportMembershipAsync(
                new NfsCheckExportMembershipRequest(export.ExportPath, export.SourcePath, sourcePath, cancellationToken, Caller)).ConfigureAwait(false);
            return response.IsMember;
        }

        internal Task<NfsObjectReferenceResponse> RetainObjectAsync(string exportPath, string sourcePath, NfsFileHandleIdentity objectIdentity, CancellationToken cancellationToken)
        {
            return RequireObjectIdentity().RetainObjectAsync(
                new NfsObjectReferenceRequest(exportPath, sourcePath, objectIdentity, cancellationToken, Caller));
        }

        internal Task<NfsObjectReferenceResponse> ReleaseObjectAsync(string exportPath, string sourcePath, NfsFileHandleIdentity objectIdentity, CancellationToken cancellationToken)
        {
            return RequireObjectIdentity().ReleaseObjectAsync(
                new NfsObjectReferenceRequest(exportPath, sourcePath, objectIdentity, cancellationToken, Caller));
        }

        internal Task<NfsReadDirectoryPageResponse> ReadDirectoryPageAsync(
            string directorySourcePath,
            ulong cookie,
            ulong cookieVerifier,
            uint entryByteBudget,
            uint byteBudget,
            CancellationToken cancellationToken)
        {
            INfsDirectoryPaging paging = _Server.Settings.InstrumentedDirectoryPaging
                ?? throw new NotSupportedException("The host does not provide the directory-paging capability.");
            return ReadDirectoryPageCoreAsync(paging, directorySourcePath, cookie, cookieVerifier, entryByteBudget, byteBudget, cancellationToken);
        }

        internal Task<bool> IsDirectoryEmptyAsync(string directorySourcePath, CancellationToken cancellationToken)
        {
            return NfsNamespaceSupport.IsDirectoryEmptyAsync(_Server, directorySourcePath, cancellationToken);
        }

        internal Task<bool> IsSameOrBeneathAsync(OpenNfsExportDefinition export, string startSourcePath, string ancestorSourcePath, CancellationToken cancellationToken)
        {
            return NfsNamespaceSupport.IsSameOrBeneathAsync(_Server, export, startSourcePath, ancestorSourcePath, cancellationToken);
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
                new NfsLockRequest(operation, target, owner, range, exclusive, block: false, reclaim, state: 0, cancellationToken, Caller));
        }

        private static async Task<NfsReadDirectoryPageResponse> ReadDirectoryPageCoreAsync(
            INfsDirectoryPaging paging,
            string directorySourcePath,
            ulong cookie,
            ulong cookieVerifier,
            uint entryByteBudget,
            uint byteBudget,
            CancellationToken cancellationToken)
        {
            NfsReadDirectoryPageResponse? page = await paging.ReadDirectoryPageAsync(
                new NfsReadDirectoryPageRequest(
                    directorySourcePath,
                    cookie,
                    cookie == 0UL ? 0UL : cookieVerifier,
                    NfsDirectoryPagingSupport.ComputeMaximumEntryCount(entryByteBudget),
                    byteBudget,
                    cancellationToken,
                    Caller)).ConfigureAwait(false);
            return page ?? throw new InvalidOperationException("The file system returned no directory page.");
        }

        private async Task<NfsFileHandle> CreateFileHandleCoreAsync(NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            NfsCreateFileHandleResponse response = await _Server.CreateFileHandleAsync(
                new NfsCreateFileHandleRequest(target, cancellationToken, Caller)).ConfigureAwait(false);
            return response.FileHandle;
        }

        private INfsObjectIdentity RequireObjectIdentity()
        {
            return _Server.Settings.InstrumentedObjectIdentity
                ?? throw new NotSupportedException("The host does not provide the object-identity capability.");
        }
    }
}
