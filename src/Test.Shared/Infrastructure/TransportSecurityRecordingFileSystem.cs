namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Local file system decorator that records <see cref="RpcTransportSecurity.Current"/> inside every call, so tests can see
    /// what the RPC transport layer exposes to code running for the current RPC.
    /// </summary>
    internal sealed class TransportSecurityRecordingFileSystem : INfsFileSystem
    {
        private readonly INfsFileSystem _Inner = LocalNfsFileSystem.Default;

        internal ConcurrentQueue<RpcTransportSecurity> Observed { get; } = new ConcurrentQueue<RpcTransportSecurity>();

        internal RpcTransportSecurity? LastObserved { get; private set; }

        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            Record();
            return _Inner.GetPathInfoAsync(request);
        }

        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            Record();
            return _Inner.LookupPathAsync(request);
        }

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            Record();
            return _Inner.ReadDirectoryAsync(request);
        }

        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            Record();
            return _Inner.ReadFileAsync(request);
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            Record();
            return _Inner.ReadSymbolicLinkAsync(request);
        }

        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            Record();
            return _Inner.WriteFileAsync(request);
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            Record();
            return _Inner.CommitFileAsync(request);
        }

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            Record();
            return _Inner.CreatePathAsync(request);
        }

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            Record();
            return _Inner.CreateSymbolicLinkAsync(request);
        }

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            Record();
            return _Inner.CreateHardLinkAsync(request);
        }

        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            Record();
            return _Inner.DeletePathAsync(request);
        }

        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            Record();
            return _Inner.RenamePathAsync(request);
        }

        private void Record()
        {
            RpcTransportSecurity current = RpcTransportSecurity.Current;
            LastObserved = current;
            Observed.Enqueue(current);
        }
    }
}
