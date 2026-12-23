namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Sparse-file capability over files of a local directory, for NFSv4.2 wire tests: every byte is data (no holes are
    /// tracked), ALLOCATE extends the file, DEALLOCATE writes zeros, and READ_PLUS returns one data extent.
    /// </summary>
    internal sealed class HardeningV42LocalSparse : INfsSparse
    {
        public ValueTask<NfsSeekResponse> SeekAsync(NfsSeekRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            ulong length = (ulong)new FileInfo(request.SourcePath).Length;
            if (request.Offset >= length)
            {
                return ValueTask.FromResult(new NfsSeekResponse(length, true));
            }

            // All bytes are data, so the next data is at the offset and the next hole is the end of the file.
            return ValueTask.FromResult(request.SearchForData ? new NfsSeekResponse(request.Offset, false) : new NfsSeekResponse(length, false));
        }

        public ValueTask<NfsAllocateResponse> AllocateAsync(NfsAllocateRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            using (FileStream stream = new FileStream(request.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                ulong end = request.Offset + request.Length;
                if ((ulong)stream.Length < end)
                {
                    stream.SetLength((long)end);
                }
            }

            return ValueTask.FromResult(NfsAllocateResponse.Success);
        }

        public ValueTask<NfsDeallocateResponse> DeallocateAsync(NfsDeallocateRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            using (FileStream stream = new FileStream(request.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                long start = (long)Math.Min(request.Offset, (ulong)stream.Length);
                long end = (long)Math.Min(request.Offset + request.Length, (ulong)stream.Length);
                stream.Position = start;
                stream.Write(new byte[end - start]);
            }

            return ValueTask.FromResult(NfsDeallocateResponse.Success);
        }

        public ValueTask<NfsReadSparseResponse> ReadSparseAsync(NfsReadSparseRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            using FileStream stream = new FileStream(request.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ulong length = (ulong)stream.Length;
            if (request.Offset >= length)
            {
                return ValueTask.FromResult(new NfsReadSparseResponse(Array.Empty<NfsSparseExtent>(), true));
            }

            int count = (int)Math.Min(request.Count, length - request.Offset);
            byte[] data = new byte[count];
            stream.Position = (long)request.Offset;
            stream.ReadExactly(data);
            return ValueTask.FromResult(new NfsReadSparseResponse(new[] { NfsSparseExtent.ForData(request.Offset, data) }, request.Offset + (ulong)count >= length));
        }
    }
}
