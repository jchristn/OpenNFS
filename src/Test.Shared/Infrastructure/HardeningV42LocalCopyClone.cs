namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Copy and clone capability over files of a local directory, for NFSv4.2 wire tests: both copy the byte range (a count of
    /// zero copies to the end of the source, RFC 7862 Sections 15.2.3 and 15.13.3).
    /// </summary>
    internal sealed class HardeningV42LocalCopyClone : INfsCopyClone
    {
        private int _CopyCount;
        private int _CloneCount;

        internal int CopyCount => Volatile.Read(ref _CopyCount);

        internal int CloneCount => Volatile.Read(ref _CloneCount);

        public ValueTask<NfsCopyResponse> CopyAsync(NfsCopyRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Interlocked.Increment(ref _CopyCount);
            ulong copied = CopyRange(request.SourcePath, request.DestinationPath, request.SourceOffset, request.DestinationOffset, request.Count);
            return ValueTask.FromResult(new NfsCopyResponse(copied, committedToStableStorage: true));
        }

        public ValueTask<NfsCloneResponse> CloneAsync(NfsCloneRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Interlocked.Increment(ref _CloneCount);
            _ = CopyRange(request.SourcePath, request.DestinationPath, request.SourceOffset, request.DestinationOffset, request.Count);
            return ValueTask.FromResult(NfsCloneResponse.Success);
        }

        private static ulong CopyRange(string sourcePath, string destinationPath, ulong sourceOffset, ulong destinationOffset, ulong count)
        {
            byte[] source = File.ReadAllBytes(sourcePath);
            ulong available = sourceOffset >= (ulong)source.Length ? 0UL : (ulong)source.Length - sourceOffset;
            ulong length = count == 0UL ? available : Math.Min(count, available);
            using FileStream destination = new FileStream(destinationPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            destination.Position = (long)destinationOffset;
            destination.Write(source, (int)sourceOffset, (int)length);
            return length;
        }
    }
}
