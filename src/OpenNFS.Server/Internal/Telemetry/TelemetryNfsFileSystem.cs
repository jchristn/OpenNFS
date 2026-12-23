namespace OpenNFS.Server.Internal.Telemetry
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Decorates a host-supplied <see cref="INfsFileSystem"/> so every call records an <c>opennfs.server.backend.duration</c>
    /// measurement and a <c>&lt;capability&gt; &lt;operation&gt;</c> span. Protocol handlers call through this decorator; the public
    /// settings and capability properties keep returning the host's original instance.
    /// </summary>
    /// <remarks>Thread safe when the decorated instance is.</remarks>
    internal sealed class TelemetryNfsFileSystem : INfsFileSystem
    {
        private const string Capability = OpenNfsTelemetryNames.CapabilityFileSystem;

        private readonly INfsFileSystem _Inner;
        private readonly IFileHandleLifecycle? _HandleLifecycle;
        private readonly NfsRemovedFileCoordinator? _RemovedFiles;

        internal TelemetryNfsFileSystem(INfsFileSystem inner)
            : this(inner, null)
        {
        }

        internal TelemetryNfsFileSystem(INfsFileSystem inner, IFileHandleLifecycle? handleLifecycle)
            : this(inner, handleLifecycle, null)
        {
        }

        internal TelemetryNfsFileSystem(INfsFileSystem inner, IFileHandleLifecycle? handleLifecycle, NfsRemovedFileCoordinator? removedFiles)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _Inner = inner;
            _HandleLifecycle = handleLifecycle;
            _RemovedFiles = removedFiles;
        }

        internal INfsFileSystem Inner => _Inner;

        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "get_path_info", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.GetPathInfoAsync(value));
        }

        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "lookup_path", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.LookupPathAsync(value));
        }

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "read_directory", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReadDirectoryAsync(value));
        }

        public async Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            NfsReadFileResponse response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "read_file", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReadFileAsync(value)).ConfigureAwait(false);
            if (response is not null)
            {
                OpenNfsServerInstrumentation.RecordIoBytes(OpenNfsTelemetryNames.DirectionRead, response.Data.Length);
            }

            return response!;
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "read_symbolic_link", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReadSymbolicLinkAsync(value));
        }

        public async Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            NfsWriteFileResponse response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "write_file", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.WriteFileAsync(value)).ConfigureAwait(false);
            if (response is not null)
            {
                OpenNfsServerInstrumentation.RecordIoBytes(OpenNfsTelemetryNames.DirectionWrite, response.BytesWritten);
            }

            return response!;
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "commit_file", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.CommitFileAsync(value));
        }

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "create_path", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.CreatePathAsync(value));
        }

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "create_symbolic_link", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.CreateSymbolicLinkAsync(value));
        }

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "create_hard_link", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.CreateHardLinkAsync(value));
        }

        public async Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            string removed = NfsSourcePath.Combine(request.ParentDirectorySourcePath, request.EntryName);
            string? retainedPath = null;

            // The check for open state and the removal must not interleave with an OPEN of the same name on another
            // connection, or the OPEN could get state on a file that is then removed without being kept.
            using NfsSourcePathLock names = _RemovedFiles is null
                ? NfsSourcePathLock.None
                : await _RemovedFiles.LockNamesAsync(new string?[] { removed }, request.CancellationToken).ConfigureAwait(false);
            names.EnterFlow();
            if (_RemovedFiles is not null && request.PathKind == NfsPathKind.File)
            {
                // RFC 7530 section 16.16, RFC 8881 section 18.25: a file a client holds open continues to exist until its
                // last open is closed, so its handle must keep working (section 4.2.3).
                retainedPath = await _RemovedFiles.RetainIfHeldAsync(removed, request.CancellationToken).ConfigureAwait(false);
            }

            NfsDeletePathResponse response;
            try
            {
                response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "delete_path", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.DeletePathAsync(value)).ConfigureAwait(false);
            }
            catch
            {
                if (retainedPath is not null)
                {
                    await _RemovedFiles!.UndoRetainAsync(removed, retainedPath, CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }

            if (_HandleLifecycle is not null)
            {
                await _HandleLifecycle.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(removed, request.CancellationToken)).ConfigureAwait(false);
            }

            return response;
        }

        public async Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            string source = NfsSourcePath.Combine(request.SourceParentDirectorySourcePath, request.SourceEntryName);
            string destination = NfsSourcePath.Combine(request.DestinationParentDirectorySourcePath, request.DestinationEntryName);
            string? retainedPath = null;
            using NfsSourcePathLock names = _RemovedFiles is null
                ? NfsSourcePathLock.None
                : await _RemovedFiles.LockNamesAsync(new string?[] { source, destination }, request.CancellationToken).ConfigureAwait(false);
            names.EnterFlow();
            if (_RemovedFiles is not null
                && request.ReplaceExistingDestination
                && request.SourcePathKind != NfsPathKind.Directory
                && !NfsStateSourcePaths.AreSamePath(source, destination))
            {
                retainedPath = await RetainReplacedFileAsync(source, destination, request.CancellationToken).ConfigureAwait(false);
            }

            NfsRenamePathResponse response;
            try
            {
                response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "rename_path", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.RenamePathAsync(value)).ConfigureAwait(false);
            }
            catch
            {
                if (retainedPath is not null)
                {
                    await _RemovedFiles!.UndoRetainAsync(destination, retainedPath, CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }

            if (_HandleLifecycle is not null)
            {
                await _HandleLifecycle.PathRenamedAsync(
                    new NfsFileHandlePathRenamedRequest(source, destination, response.ReplacedExistingDestination, request.CancellationToken)).ConfigureAwait(false);
            }

            if (_RemovedFiles is not null)
            {
                await _RemovedFiles.MoveStateAsync(source, destination, request.CancellationToken).ConfigureAwait(false);
            }

            return response;
        }

        private async Task<string?> RetainReplacedFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse destinationInfo = await _Inner.GetPathInfoAsync(new NfsGetPathInfoRequest(destination, cancellationToken)).ConfigureAwait(false);
            if (destinationInfo.PathInfo.Kind != NfsPathKind.File)
            {
                return null;
            }

            if (destinationInfo.PathInfo.FileId.HasValue)
            {
                // Renaming one name of a file onto another name of the same file removes nothing.
                NfsGetPathInfoResponse sourceInfo = await _Inner.GetPathInfoAsync(new NfsGetPathInfoRequest(source, cancellationToken)).ConfigureAwait(false);
                if (sourceInfo.PathInfo.FileId == destinationInfo.PathInfo.FileId)
                {
                    return null;
                }
            }

            return await _RemovedFiles!.RetainIfHeldAsync(destination, cancellationToken).ConfigureAwait(false);
        }
    }
}
