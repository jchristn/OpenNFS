namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Delegates to an inner file system and records the largest READ count and WRITE length the server asked the host
    /// for, so a test can prove a client's oversized count never reaches the host.
    /// </summary>
    internal sealed class IoSizeRecordingNfsFileSystem : INfsFileSystem
    {
        private readonly INfsFileSystem _Inner;
        private long _LargestReadCount;
        private long _LargestWriteLength;

        internal IoSizeRecordingNfsFileSystem(INfsFileSystem inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _Inner = inner;
        }

        internal long LargestReadCount => Interlocked.Read(ref _LargestReadCount);

        internal long LargestWriteLength => Interlocked.Read(ref _LargestWriteLength);

        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request) => _Inner.GetPathInfoAsync(request);

        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request) => _Inner.LookupPathAsync(request);

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request) => _Inner.ReadDirectoryAsync(request);

        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            RecordMaximum(ref _LargestReadCount, request.Count);
            return _Inner.ReadFileAsync(request);
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request) => _Inner.ReadSymbolicLinkAsync(request);

        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            RecordMaximum(ref _LargestWriteLength, request.Data.Length);
            return _Inner.WriteFileAsync(request);
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request) => _Inner.CommitFileAsync(request);

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request) => _Inner.CreatePathAsync(request);

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request) => _Inner.CreateSymbolicLinkAsync(request);

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request) => _Inner.CreateHardLinkAsync(request);

        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request) => _Inner.DeletePathAsync(request);

        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request) => _Inner.RenamePathAsync(request);

        private static void RecordMaximum(ref long field, long value)
        {
            long current = Interlocked.Read(ref field);
            while (value > current)
            {
                long previous = Interlocked.CompareExchange(ref field, value, current);
                if (previous == current)
                {
                    return;
                }

                current = previous;
            }
        }
    }
}
