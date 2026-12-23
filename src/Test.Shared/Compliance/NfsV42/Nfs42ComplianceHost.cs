namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A file-backed <see cref="INfsSparse"/> and <see cref="INfsCopyClone"/> host for the NFSv4.2 compliance cases. Every
    /// file is one data extent (no holes); ALLOCATE extends a file, DEALLOCATE zeroes the range, COPY and CLONE copy bytes.
    /// It records the source path of every call. Thread safety: calls are serialized with a lock.
    /// </summary>
    internal sealed class Nfs42ComplianceHost : INfsSparse, INfsCopyClone
    {
        private readonly object _Gate = new object();
        private readonly List<string> _Calls = new List<string>();

        /// <summary>Gets the calls made so far, as <c>Operation:path</c>.</summary>
        internal IReadOnlyList<string> Calls
        {
            get
            {
                lock (_Gate)
                {
                    return _Calls.ToArray();
                }
            }
        }

        /// <inheritdoc />
        public ValueTask<NfsSeekResponse> SeekAsync(NfsSeekRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            long length = Record("SEEK", request.SourcePath);
            if (request.SearchForData)
            {
                bool beyond = request.Offset >= (ulong)length;
                return ValueTask.FromResult(new NfsSeekResponse(beyond ? (ulong)length : request.Offset, beyond));
            }

            // The only hole is the virtual one at end of file (RFC 7862 15.11.3).
            return ValueTask.FromResult(new NfsSeekResponse((ulong)length, request.Offset >= (ulong)length));
        }

        /// <inheritdoc />
        public ValueTask<NfsAllocateResponse> AllocateAsync(NfsAllocateRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Record("ALLOCATE", request.SourcePath);
            lock (_Gate)
            {
                using FileStream stream = new FileStream(request.SourcePath, FileMode.Open, FileAccess.ReadWrite);
                long end = checked((long)(request.Offset + request.Length));
                if (stream.Length < end)
                {
                    stream.SetLength(end);
                }
            }

            return ValueTask.FromResult(NfsAllocateResponse.Success);
        }

        /// <inheritdoc />
        public ValueTask<NfsDeallocateResponse> DeallocateAsync(NfsDeallocateRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Record("DEALLOCATE", request.SourcePath);
            lock (_Gate)
            {
                using FileStream stream = new FileStream(request.SourcePath, FileMode.Open, FileAccess.ReadWrite);
                long start = Math.Min((long)request.Offset, stream.Length);
                long end = Math.Min(checked((long)(request.Offset + request.Length)), stream.Length);
                if (end > start)
                {
                    stream.Position = start;
                    stream.Write(new byte[end - start]);
                }
            }

            return ValueTask.FromResult(NfsDeallocateResponse.Success);
        }

        /// <inheritdoc />
        public ValueTask<NfsReadSparseResponse> ReadSparseAsync(NfsReadSparseRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Record("READ_PLUS", request.SourcePath);
            byte[] all = File.ReadAllBytes(request.SourcePath);
            if (request.Offset >= (ulong)all.Length)
            {
                return ValueTask.FromResult(new NfsReadSparseResponse(Array.Empty<NfsSparseExtent>(), true));
            }

            int start = (int)request.Offset;
            int count = (int)Math.Min((ulong)request.Count, (ulong)(all.Length - start));
            NfsSparseExtent extent = NfsSparseExtent.ForData(request.Offset, all.AsSpan(start, count));
            return ValueTask.FromResult(new NfsReadSparseResponse(new[] { extent }, start + count >= all.Length));
        }

        /// <inheritdoc />
        public ValueTask<NfsCopyResponse> CopyAsync(NfsCopyRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Record("COPY", request.SourcePath);
            ulong copied = CopyBytes(request.SourcePath, request.DestinationPath, request.SourceOffset, request.DestinationOffset, request.Count);
            return ValueTask.FromResult(new NfsCopyResponse(copied, committedToStableStorage: true));
        }

        /// <inheritdoc />
        public ValueTask<NfsCloneResponse> CloneAsync(NfsCloneRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Record("CLONE", request.SourcePath);
            _ = CopyBytes(request.SourcePath, request.DestinationPath, request.SourceOffset, request.DestinationOffset, request.Count);
            return ValueTask.FromResult(NfsCloneResponse.Success);
        }

        private ulong CopyBytes(string sourcePath, string destinationPath, ulong sourceOffset, ulong destinationOffset, ulong count)
        {
            lock (_Gate)
            {
                byte[] source = File.ReadAllBytes(sourcePath);
                ulong available = sourceOffset >= (ulong)source.Length ? 0UL : (ulong)source.Length - sourceOffset;

                // RFC 7862 15.2.3 and 15.13.3: a count of 0 means to the end of the source file.
                ulong length = count == 0UL ? available : Math.Min(count, available);
                using FileStream destination = new FileStream(destinationPath, FileMode.Open, FileAccess.ReadWrite);
                destination.Position = (long)destinationOffset;
                destination.Write(source, (int)sourceOffset, (int)length);
                return length;
            }
        }

        private long Record(string operation, string path)
        {
            lock (_Gate)
            {
                _Calls.Add(operation + ":" + path);
                return Directory.Exists(path) ? 0L : new FileInfo(path).Length;
            }
        }
    }
}
