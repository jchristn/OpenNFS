namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A <see cref="LocalNfsFileSystem"/> (with its attribute mutation and removed-file retention) whose host calls can be
    /// paused at a chosen path, so a case can interleave operations of two connections deterministically: the first
    /// lookup or path-info call that names the path of <see cref="PauseLookup"/>, or the first delete of the path of
    /// <see cref="PauseDelete"/>, waits until the pause is resumed.
    /// </summary>
    internal sealed class PausingLocalFileSystem : INfsFileSystem, INfsAttributeMutation, INfsRemovedFileRetention
    {
        private readonly LocalNfsFileSystem _Inner = new LocalNfsFileSystem();
        private HostCallPause? _LookupPause;
        private HostCallPause? _DeletePause;

        /// <summary>Gets the number of removed files the host keeps.</summary>
        internal int RetainedFileCount => _Inner.RetainedFileCount;

        /// <summary>Arms a pause for the next lookup or path-info call that names <paramref name="sourcePath"/>.</summary>
        /// <param name="sourcePath">Full source path of the entry.</param>
        /// <returns>The pause.</returns>
        internal HostCallPause PauseLookup(string sourcePath)
        {
            HostCallPause pause = new HostCallPause(sourcePath);
            _LookupPause = pause;
            return pause;
        }

        /// <summary>Arms a pause for the next delete of <paramref name="sourcePath"/>.</summary>
        /// <param name="sourcePath">Full source path of the entry.</param>
        /// <returns>The pause.</returns>
        internal HostCallPause PauseDelete(string sourcePath)
        {
            HostCallPause pause = new HostCallPause(sourcePath);
            _DeletePause = pause;
            return pause;
        }

        public async Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await PauseIfNamedAsync(_LookupPause, request.SourcePath, request.CancellationToken).ConfigureAwait(false);
            return await _Inner.GetPathInfoAsync(request).ConfigureAwait(false);
        }

        public async Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await PauseIfNamedAsync(_LookupPause, Path.Combine(request.DirectorySourcePath, request.EntryName), request.CancellationToken).ConfigureAwait(false);
            return await _Inner.LookupPathAsync(request).ConfigureAwait(false);
        }

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            return _Inner.ReadDirectoryAsync(request);
        }

        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            return _Inner.ReadFileAsync(request);
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            return _Inner.ReadSymbolicLinkAsync(request);
        }

        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            return _Inner.WriteFileAsync(request);
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            return _Inner.CommitFileAsync(request);
        }

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            return _Inner.CreatePathAsync(request);
        }

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            return _Inner.CreateSymbolicLinkAsync(request);
        }

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            return _Inner.CreateHardLinkAsync(request);
        }

        public async Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await PauseIfNamedAsync(_DeletePause, Path.Combine(request.ParentDirectorySourcePath, request.EntryName), request.CancellationToken).ConfigureAwait(false);
            return await _Inner.DeletePathAsync(request).ConfigureAwait(false);
        }

        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            return _Inner.RenamePathAsync(request);
        }

        public Task<NfsSetAttributesResponse> SetAttributesAsync(NfsSetAttributesRequest request)
        {
            return _Inner.SetAttributesAsync(request);
        }

        public Task<NfsRetainRemovedFileResponse> RetainRemovedFileAsync(NfsRetainRemovedFileRequest request)
        {
            return _Inner.RetainRemovedFileAsync(request);
        }

        public Task ReleaseRemovedFileAsync(NfsReleaseRemovedFileRequest request)
        {
            return _Inner.ReleaseRemovedFileAsync(request);
        }

        private static async Task PauseIfNamedAsync(HostCallPause? pause, string sourcePath, CancellationToken cancellationToken)
        {
            if (pause is null || !string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(pause.SourcePath), StringComparison.Ordinal))
            {
                return;
            }

            await pause.WaitIfFirstAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
