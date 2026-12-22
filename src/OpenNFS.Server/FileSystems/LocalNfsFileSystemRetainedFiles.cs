namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Win32.SafeHandles;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// The files a <see cref="LocalNfsFileSystem"/> keeps open after the server removed or replaced them while clients
    /// held them open. Each is reachable under a retained source path that names no directory entry: a name beside the
    /// file system root that no client can look up, create, rename, or remove.
    /// </summary>
    internal sealed class LocalNfsFileSystemRetainedFiles
    {
        internal const string RetainedNamePrefix = ".onfs-retained-";

        private const uint PermissionBitsMask = 0xFFFU;
        private const int MaximumNameAttempts = 8;
        private const string WindowsUnsupported = "Retained removed files are supported on Linux and macOS.";

        private readonly ConcurrentDictionary<string, LocalNfsRetainedFile> _Files = new ConcurrentDictionary<string, LocalNfsRetainedFile>(StringComparer.Ordinal);

        internal int Count => _Files.Count;

        internal bool TryGet(string sourcePath, out LocalNfsRetainedFile retained)
        {
            if (_Files.IsEmpty || string.IsNullOrEmpty(sourcePath))
            {
                retained = null!;
                return false;
            }

            return _Files.TryGetValue(sourcePath, out retained!);
        }

        /// <summary>
        /// Opens the regular file at <paramref name="sourcePath"/> and keeps it open under a new retained path. Returns
        /// null on Windows, for anything that is not a regular file, and when the file cannot be opened.
        /// </summary>
        internal string? Retain(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            if (OperatingSystem.IsWindows())
            {
                // Windows does not let a removed file's open handle outlive its name in general; keep the old behavior.
                return null;
            }

            if (TryGet(sourcePath, out LocalNfsRetainedFile existing))
            {
                return existing.RetainedPath;
            }

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(sourcePath);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }

            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                return null;
            }

            SafeFileHandle? handle = TryOpen(sourcePath, FileAccess.ReadWrite);
            bool writable = handle is not null;
            handle ??= TryOpen(sourcePath, FileAccess.Read);
            if (handle is null)
            {
                return null;
            }

            ulong? fileId = LocalNfsFileSystemHardLinks.TryReadStat(handle, out _, out ulong statFileId) ? statFileId : null;
            string root = Path.GetPathRoot(Path.GetFullPath(sourcePath)) ?? Path.DirectorySeparatorChar.ToString();
            for (int attempt = 0; attempt < MaximumNameAttempts; attempt++)
            {
                string retainedPath = Path.Combine(root, RetainedNamePrefix + Guid.NewGuid().ToString("N"));
                if (File.Exists(retainedPath) || Directory.Exists(retainedPath))
                {
                    continue;
                }

                LocalNfsRetainedFile retained = new LocalNfsRetainedFile(retainedPath, handle, writable, fileId);
                if (_Files.TryAdd(retainedPath, retained))
                {
                    return retainedPath;
                }
            }

            handle.Dispose();
            return null;
        }

        internal void Release(string retainedPath)
        {
            ArgumentException.ThrowIfNullOrEmpty(retainedPath);
            if (_Files.TryRemove(retainedPath, out LocalNfsRetainedFile? retained))
            {
                retained.Dispose();
            }
        }

        internal static NfsPathInfo GetPathInfo(LocalNfsRetainedFile retained)
        {
            ArgumentNullException.ThrowIfNull(retained);
            if (OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException(WindowsUnsupported);
            }

            SafeFileHandle handle = retained.Handle;
            DateTime accessTime = File.GetLastAccessTimeUtc(handle);
            DateTime writeTime = File.GetLastWriteTimeUtc(handle);
            DateTime creationTime = File.GetCreationTimeUtc(handle);
            uint? linkCount = LocalNfsFileSystemHardLinks.TryReadStat(handle, out uint statLinkCount, out _) ? statLinkCount : null;
            return new NfsPathInfo(
                retained.RetainedPath,
                NfsPathKind.File,
                (ulong)RandomAccess.GetLength(handle),
                Normalize(accessTime),
                Normalize(writeTime),
                Normalize(writeTime >= creationTime ? writeTime : creationTime),
                (uint)File.GetUnixFileMode(handle) & PermissionBitsMask)
            {
                LinkCount = linkCount,
                FileId = retained.FileId,
            };
        }

        internal static async Task<NfsReadFileResponse> ReadAsync(LocalNfsRetainedFile retained, ulong offset, uint count, CancellationToken cancellationToken)
        {
            long length = RandomAccess.GetLength(retained.Handle);
            if (offset >= (ulong)length)
            {
                return new NfsReadFileResponse(Array.Empty<byte>(), endOfFile: true);
            }

            int requested = (int)Math.Min(Math.Min((ulong)count, (ulong)int.MaxValue), (ulong)length - offset);
            byte[] buffer = new byte[requested];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await RandomAccess.ReadAsync(retained.Handle, buffer.AsMemory(total), checked((long)offset + total), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            byte[] data = buffer;
            if (total != buffer.Length)
            {
                data = new byte[total];
                Array.Copy(buffer, data, total);
            }

            bool endOfFile = (long)offset + total >= RandomAccess.GetLength(retained.Handle);
            return new NfsReadFileResponse(data, endOfFile);
        }

        internal static async Task<NfsWriteFileResponse> WriteAsync(LocalNfsRetainedFile retained, ulong offset, ReadOnlyMemory<byte> data, NfsWriteStability stability, CancellationToken cancellationToken)
        {
            RequireWritable(retained);
            if (!data.IsEmpty)
            {
                await RandomAccess.WriteAsync(retained.Handle, data, checked((long)offset), cancellationToken).ConfigureAwait(false);
            }

            if (stability != NfsWriteStability.Unstable)
            {
                LocalNfsFileSystemHardLinks.FlushToDisk(retained.Handle);
            }

            return new NfsWriteFileResponse(GetPathInfo(retained), (uint)data.Length, stability);
        }

        internal static NfsCommitFileResponse Commit(LocalNfsRetainedFile retained)
        {
            LocalNfsFileSystemHardLinks.FlushToDisk(retained.Handle);
            return new NfsCommitFileResponse(GetPathInfo(retained));
        }

        internal static NfsSetAttributesResponse SetAttributes(LocalNfsRetainedFile retained, NfsSetAttributesRequest request)
        {
            ArgumentNullException.ThrowIfNull(retained);
            ArgumentNullException.ThrowIfNull(request);
            if (OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException(WindowsUnsupported);
            }

            if ((request.UserId.HasValue && request.UserId.Value != 0U)
                || (request.GroupId.HasValue && request.GroupId.Value != 0U))
            {
                throw new NotSupportedException("The built-in local file system does not support changing the numeric owner or group.");
            }

            if (request.Size.HasValue)
            {
                RequireWritable(retained);
                RandomAccess.SetLength(retained.Handle, checked((long)request.Size.Value));
                LocalNfsFileSystemHardLinks.FlushToDisk(retained.Handle);
            }

            if (request.Mode.HasValue)
            {
                File.SetUnixFileMode(retained.Handle, (UnixFileMode)(request.Mode.Value & PermissionBitsMask));
            }

            if (request.AccessTimeUtc.HasValue)
            {
                File.SetLastAccessTimeUtc(retained.Handle, request.AccessTimeUtc.Value.UtcDateTime);
            }

            if (request.ModificationTimeUtc.HasValue)
            {
                File.SetLastWriteTimeUtc(retained.Handle, request.ModificationTimeUtc.Value.UtcDateTime);
            }

            return new NfsSetAttributesResponse(GetPathInfo(retained));
        }

        private static void RequireWritable(LocalNfsRetainedFile retained)
        {
            if (!retained.Writable)
            {
                throw new UnauthorizedAccessException("The removed file was kept open for reading only, because the host denied opening it for writing.");
            }
        }

        private static SafeFileHandle? TryOpen(string sourcePath, FileAccess access)
        {
            try
            {
                return File.OpenHandle(sourcePath, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static DateTimeOffset Normalize(DateTime timestampUtc)
        {
            DateTime utc = timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc : timestampUtc.ToUniversalTime();
            if (utc < DateTime.UnixEpoch)
            {
                utc = DateTime.UnixEpoch;
            }

            return new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        }
    }
}
