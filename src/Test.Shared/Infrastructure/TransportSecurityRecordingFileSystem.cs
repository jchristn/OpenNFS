namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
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

        internal ConcurrentQueue<NfsCallerContext> Callers { get; } = new ConcurrentQueue<NfsCallerContext>();

        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            Record(request.Caller);
            return _Inner.GetPathInfoAsync(request);
        }

        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            Record(request.Caller);
            return _Inner.LookupPathAsync(request);
        }

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            Record(request.Caller);
            return _Inner.ReadDirectoryAsync(request);
        }

        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            Record(request.Caller);
            return _Inner.ReadFileAsync(request);
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            Record(request.Caller);
            return _Inner.ReadSymbolicLinkAsync(request);
        }

        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            Record(request.Caller);
            return _Inner.WriteFileAsync(request);
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            Record(request.Caller);
            return _Inner.CommitFileAsync(request);
        }

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            Record(request.Caller);
            return _Inner.CreatePathAsync(request);
        }

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            Record(request.Caller);
            return _Inner.CreateSymbolicLinkAsync(request);
        }

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            Record(request.Caller);
            return _Inner.CreateHardLinkAsync(request);
        }

        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            Record(request.Caller);
            return _Inner.DeletePathAsync(request);
        }

        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            Record(request.Caller);
            return _Inner.RenamePathAsync(request);
        }

        private void Record(NfsCallerContext? caller)
        {
            if (caller is not null)
            {
                Callers.Enqueue(caller);
            }

            RpcTransportSecurity current = RpcTransportSecurity.Current;
            LastObserved = current;
            Observed.Enqueue(current);
        }
    }
}
