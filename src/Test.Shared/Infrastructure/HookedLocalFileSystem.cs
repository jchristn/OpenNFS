namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A local file system whose calls a test can fail, that answers access checks as the test says, and that reports an owner.
    /// </summary>
    internal sealed class HookedLocalFileSystem : INfsFileSystem, INfsAttributeMutation, INfsAccessControl, INfsSpecialFiles, INfsSpaceInformation
    {
        private readonly LocalNfsFileSystem _Inner = new LocalNfsFileSystem();

        /// <summary>Gets or sets a function from the name of a call to the exception it fails with, or null.</summary>
        internal Func<string, Exception?> Fail { get; set; } = static _ => null;

        /// <summary>Gets or sets a value indicating whether calls throw at once instead of returning a failed task.</summary>
        internal bool FailSynchronously { get; set; }

        /// <summary>Gets or sets the rights every access check grants.</summary>
        internal NfsAccessRights Granted { get; set; } = (NfsAccessRights)0x3F;

        /// <summary>Gets or sets a function that decides the rights per request, or null to grant <see cref="Granted"/>.</summary>
        internal Func<NfsCheckAccessRequest, NfsAccessRights>? RightsOf { get; set; }

        /// <summary>Gets the access checks the server asked for.</summary>
        internal List<NfsCheckAccessRequest> AccessChecks { get; } = new List<NfsCheckAccessRequest>();

        /// <summary>Gets the last request for a special file.</summary>
        internal NfsCreateSpecialFileRequest? SpecialFileRequest { get; private set; }

        /// <summary>Gets or sets the owner the file system reports.</summary>
        internal uint? Uid { get; set; }

        /// <summary>Gets or sets the group the file system reports.</summary>
        internal uint? Gid { get; set; }

        /// <inheritdoc />
        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request) =>
            RunAsync("get_path_info", async () => new NfsGetPathInfoResponse(WithOwner((await _Inner.GetPathInfoAsync(request).ConfigureAwait(false)).PathInfo)));

        /// <inheritdoc />
        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request) =>
            RunAsync("lookup_path", async () => new NfsLookupPathResponse(WithOwner((await _Inner.LookupPathAsync(request).ConfigureAwait(false)).PathInfo)));

        /// <inheritdoc />
        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request) => RunAsync("read_directory", () => _Inner.ReadDirectoryAsync(request));

        /// <inheritdoc />
        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request) => RunAsync("read_file", () => _Inner.ReadFileAsync(request));

        /// <inheritdoc />
        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request) => RunAsync("read_symbolic_link", () => _Inner.ReadSymbolicLinkAsync(request));

        /// <inheritdoc />
        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request) => RunAsync("write_file", () => _Inner.WriteFileAsync(request));

        /// <inheritdoc />
        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request) => RunAsync("commit_file", () => _Inner.CommitFileAsync(request));

        /// <inheritdoc />
        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request) => RunAsync("create_path", () => _Inner.CreatePathAsync(request));

        /// <inheritdoc />
        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request) => RunAsync("create_symbolic_link", () => _Inner.CreateSymbolicLinkAsync(request));

        /// <inheritdoc />
        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request) => RunAsync("create_hard_link", () => _Inner.CreateHardLinkAsync(request));

        /// <inheritdoc />
        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request) => RunAsync("delete_path", () => _Inner.DeletePathAsync(request));

        /// <inheritdoc />
        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request) => RunAsync("rename_path", () => _Inner.RenamePathAsync(request));

        /// <inheritdoc />
        public Task<NfsSetAttributesResponse> SetAttributesAsync(NfsSetAttributesRequest request) => RunAsync("set_attributes", () => _Inner.SetAttributesAsync(request));

        /// <inheritdoc />
        public Task<NfsCheckAccessResponse> CheckAccessAsync(NfsCheckAccessRequest request)
        {
            return RunAsync("check_access", () =>
            {
                lock (AccessChecks)
                {
                    AccessChecks.Add(request);
                }

                return Task.FromResult(new NfsCheckAccessResponse(RightsOf?.Invoke(request) ?? Granted));
            });
        }

        /// <inheritdoc />
        public Task<NfsCreatePathResponse> CreateSpecialFileAsync(NfsCreateSpecialFileRequest request)
        {
            SpecialFileRequest = request;
            return RunAsync("create_special_file", () => _Inner.CreateSpecialFileAsync(request));
        }

        /// <inheritdoc />
        public Task<NfsGetSpaceResponse> GetSpaceAsync(NfsGetSpaceRequest request)
        {
            return RunAsync("get_space", () => Task.FromResult(new NfsGetSpaceResponse
            {
                TotalBytes = 100UL << 30,
                FreeBytes = 60UL << 30,
                AvailableBytes = 50UL << 30,
                TotalFiles = 1000UL,
                FreeFiles = 600UL,
                AvailableFiles = 500UL,
                Unchanged = TimeSpan.FromSeconds(7),
            }));
        }

        private NfsPathInfo WithOwner(NfsPathInfo info)
        {
            return new NfsPathInfo(info.Path, info.Kind, info.Length, info.AccessTimeUtc, info.ModificationTimeUtc, info.ChangeTimeUtc, info.Mode, info.Identity)
            {
                LinkCount = info.LinkCount,
                FileId = info.FileId,
                SpecialFileKind = info.SpecialFileKind,
                Uid = Uid,
                Gid = Gid,
            };
        }

        private Task<T> RunAsync<T>(string name, Func<Task<T>> call)
        {
            Exception? failure = Fail(name);
            if (failure is null)
            {
                return call();
            }

            if (FailSynchronously)
            {
                throw failure;
            }

            return FailLaterAsync<T>(failure);
        }

        private static async Task<T> FailLaterAsync<T>(Exception failure)
        {
            await Task.Yield();
            throw failure;
        }
    }
}
