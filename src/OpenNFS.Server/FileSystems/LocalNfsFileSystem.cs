namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Built-in disk-backed <see cref="INfsFileSystem"/> implementation for host-local exports.
    /// Also implements <see cref="INfsAttributeMutation"/>, so NFS clients can truncate or extend files and change timestamps and modes.
    /// </summary>
    public sealed class LocalNfsFileSystem : INfsFileSystem, INfsAttributeMutation, INfsRemovedFileRetention, INfsSpecialFiles
    {
        private const uint OwnerWriteBit = 0x80;
        private const uint WritePermissionBits = 0x92;
        private const uint DefaultFileMode = 0x1A4;
        /// <summary>
        /// Gets a reusable default instance of the stateless local filesystem implementation.
        /// </summary>
        public static LocalNfsFileSystem Default { get; } = new LocalNfsFileSystem();

        private readonly LocalNfsFileSystemRetainedFiles _RetainedFiles = new LocalNfsFileSystemRetainedFiles();

        /// <summary>
        /// Resolves information about a host-local source path.
        /// </summary>
        /// <param name="request">Request context for the path-resolution operation.</param>
        /// <returns>Resolved path information for the supplied source path.</returns>
        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            if (_RetainedFiles.TryGet(request.SourcePath, out LocalNfsRetainedFile retained))
            {
                return Task.FromResult(new NfsGetPathInfoResponse(LocalNfsFileSystemRetainedFiles.GetPathInfo(retained)));
            }

            return Task.FromResult(new NfsGetPathInfoResponse(GetPathInfo(request.SourcePath)));
        }

        /// <summary>
        /// Resolves a child entry beneath a host-local directory path.
        /// </summary>
        /// <param name="request">Request context for the child-lookup operation.</param>
        /// <returns>Resolved path information for the requested child entry.</returns>
        /// <exception cref="UnauthorizedAccessException">The host may not search the directory (for example mode 000).</exception>
        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            string resolvedSourcePath = Path.Combine(request.DirectorySourcePath, request.EntryName);
            if (!IsRepresentableEntryName(request.EntryName))
            {
                // The host would alias this name to a different entry (for example Windows trims trailing spaces and dots),
                // so it cannot exist here.
                return Task.FromResult(new NfsLookupPathResponse(new NfsPathInfo(resolvedSourcePath, NfsPathKind.Missing)));
            }

            if (!LocalNfsFileSystemNoFollow.IsRealDirectory(request.DirectorySourcePath))
            {
                // A symbolic link is not followed as a directory: names under it are on the link's target, which may be
                // outside the export.
                return Task.FromResult(new NfsLookupPathResponse(new NfsPathInfo(resolvedSourcePath, NfsPathKind.Missing)));
            }

            NfsPathInfo pathInfo = GetPathInfo(resolvedSourcePath);
            if (!pathInfo.Exists && LocalNfsFileSystemHardLinks.IsSearchDenied(resolvedSourcePath))
            {
                // The directory may not be searched (for example mode 000): the entry is not known to be missing.
                throw new UnauthorizedAccessException("The host denied searching the directory for the entry.");
            }

            return Task.FromResult(new NfsLookupPathResponse(pathInfo));
        }

        /// <summary>
        /// Enumerates child entries beneath a host-local directory path.
        /// </summary>
        /// <param name="request">Request context for the directory-read operation.</param>
        /// <returns>The ordered child entries discovered beneath the requested directory path.</returns>
        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            List<NfsDirectoryEntryInfo> entries = new List<NfsDirectoryEntryInfo>();
            if (!LocalNfsFileSystemNoFollow.IsRealDirectory(request.DirectorySourcePath))
            {
                return Task.FromResult(new NfsReadDirectoryResponse(entries));
            }

            string[] childPaths = Directory.GetFileSystemEntries(request.DirectorySourcePath);
            Array.Sort(childPaths, StringComparer.OrdinalIgnoreCase);

            for (int index = 0; index < childPaths.Length; index++)
            {
                string childPath = childPaths[index];
                string childName = Path.GetFileName(childPath);
                entries.Add(new NfsDirectoryEntryInfo(childName, GetPathInfo(childPath)));
            }

            return Task.FromResult(new NfsReadDirectoryResponse(entries));
        }

        /// <summary>
        /// Reads a byte range from a host-local file path.
        /// </summary>
        /// <param name="request">Request context for the file-read operation.</param>
        /// <returns>The file-read result for the supplied path and byte range.</returns>
        public async Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            if (_RetainedFiles.TryGet(request.SourcePath, out LocalNfsRetainedFile retained))
            {
                return await LocalNfsFileSystemRetainedFiles.ReadAsync(retained, request.Offset, request.Count, request.CancellationToken).ConfigureAwait(false);
            }

            using FileStream? stream = LocalNfsFileSystemOwnerOverride.OpenRegularFile(request.SourcePath, FileAccess.Read, request.Caller);
            if (stream is null)
            {
                return new NfsReadFileResponse(Array.Empty<byte>(), endOfFile: true, found: false);
            }

            if (request.Offset >= (ulong)stream.Length)
            {
                return new NfsReadFileResponse(Array.Empty<byte>(), endOfFile: true);
            }

            stream.Position = checked((long)request.Offset);

            // The count comes from the wire: size the buffer by what the file can supply, never by the request alone.
            ulong remainingBytes = (ulong)stream.Length - request.Offset;
            int requestedByteCount = (int)Math.Min(Math.Min((ulong)request.Count, remainingBytes), (ulong)int.MaxValue);
            byte[] buffer = new byte[requestedByteCount];
            int totalBytesRead = 0;

            while (totalBytesRead < buffer.Length)
            {
                int bytesRead = await stream.ReadAsync(
                    buffer.AsMemory(totalBytesRead, buffer.Length - totalBytesRead),
                    request.CancellationToken).ConfigureAwait(false);

                if (bytesRead == 0)
                {
                    break;
                }

                totalBytesRead += bytesRead;
            }

            byte[] data = buffer;
            if (totalBytesRead != buffer.Length)
            {
                data = new byte[totalBytesRead];
                Array.Copy(buffer, data, totalBytesRead);
            }

            bool endOfFile = stream.Position >= stream.Length;
            return new NfsReadFileResponse(data, endOfFile);
        }

        /// <summary>
        /// Reads the target path from a host-local symbolic link path.
        /// </summary>
        /// <param name="request">Request context for the symbolic-link-read operation.</param>
        /// <returns>The symbolic-link-read result for the supplied path.</returns>
        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            NfsPathInfo pathInfo = GetPathInfo(request.SourcePath);
            if (!pathInfo.Exists || pathInfo.Kind != NfsPathKind.SymbolicLink)
            {
                return Task.FromResult(new NfsReadSymbolicLinkResponse(pathInfo, string.Empty));
            }

            FileSystemInfo fileSystemInfo = CreateFileSystemInfo(request.SourcePath);
            string targetPath = fileSystemInfo.LinkTarget ?? string.Empty;
            return Task.FromResult(new NfsReadSymbolicLinkResponse(pathInfo, targetPath));
        }

        /// <summary>
        /// Writes a byte range to a host-local file path.
        /// </summary>
        /// <param name="request">Request context for the file-write operation.</param>
        /// <returns>The file-write result for the supplied path, byte range, and stability mode.</returns>
        public async Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            if (_RetainedFiles.TryGet(request.SourcePath, out LocalNfsRetainedFile retained))
            {
                return await LocalNfsFileSystemRetainedFiles.WriteAsync(retained, request.Offset, request.Data, request.Stability, request.CancellationToken).ConfigureAwait(false);
            }

            using FileStream? stream = LocalNfsFileSystemOwnerOverride.OpenRegularFile(request.SourcePath, FileAccess.Write, request.Caller);
            if (stream is null)
            {
                return new NfsWriteFileResponse(new NfsPathInfo(request.SourcePath, NfsPathKind.Missing), 0, request.Stability);
            }

            byte[] data = request.Data.ToArray();
            NfsWriteStability committedStability = request.Stability;

            stream.Position = checked((long)request.Offset);

            if (data.Length > 0)
            {
                await stream.WriteAsync(data.AsMemory(), request.CancellationToken).ConfigureAwait(false);
            }

            switch (request.Stability)
            {
                case NfsWriteStability.Unstable:
                    break;

                case NfsWriteStability.DataSync:
                    await stream.FlushAsync(request.CancellationToken).ConfigureAwait(false);
                    break;

                default:
                    await stream.FlushAsync(request.CancellationToken).ConfigureAwait(false);
                    stream.Flush(flushToDisk: true);
                    break;
            }

            return new NfsWriteFileResponse(GetPathInfo(request.SourcePath), (uint)data.Length, committedStability);
        }

        /// <summary>
        /// Commits previously acknowledged writes for a host-local file path.
        /// </summary>
        /// <param name="request">Request context for the file-commit operation.</param>
        /// <returns>The file-commit result for the supplied path and byte range.</returns>
        public async Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            if (_RetainedFiles.TryGet(request.SourcePath, out LocalNfsRetainedFile retained))
            {
                return LocalNfsFileSystemRetainedFiles.Commit(retained);
            }

            using FileStream? stream = LocalNfsFileSystemOwnerOverride.OpenRegularFile(request.SourcePath, FileAccess.Write, request.Caller);
            if (stream is null)
            {
                return new NfsCommitFileResponse(new NfsPathInfo(request.SourcePath, NfsPathKind.Missing));
            }

            await stream.FlushAsync(request.CancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);

            return new NfsCommitFileResponse(GetPathInfo(request.SourcePath));
        }

        /// <summary>
        /// Creates a new host-local filesystem entry beneath a directory path.
        /// </summary>
        /// <param name="request">Request context for the create operation.</param>
        /// <returns>The create result for the supplied parent path, entry name, and requested kind.</returns>
        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            RequireRepresentableEntryName(request.EntryName);
            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.ParentDirectorySourcePath);
            string resolvedSourcePath = Path.Combine(request.ParentDirectorySourcePath, request.EntryName);
            if (LocalNfsFileSystemNoFollow.EntryExists(resolvedSourcePath))
            {
                // Any entry, also a dangling symbolic link, is reported as it is; a link is never followed to create its target.
                return Task.FromResult(new NfsCreatePathResponse(GetPathInfo(resolvedSourcePath), createdNew: false));
            }

            DateTime? parentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.ParentDirectorySourcePath);
            switch (request.PathKind)
            {
                case NfsPathKind.File:
                    try
                    {
                        // CreateNew is O_CREAT | O_EXCL, which never follows a symbolic link, even one created meanwhile.
                        using (FileStream stream = new FileStream(
                            resolvedSourcePath,
                            FileMode.CreateNew,
                            FileAccess.ReadWrite,
                            FileShare.ReadWrite | FileShare.Delete))
                        {
                        }
                    }
                    catch (IOException) when (!request.FailIfExists && LocalNfsFileSystemNoFollow.EntryExists(resolvedSourcePath))
                    {
                        return Task.FromResult(new NfsCreatePathResponse(GetPathInfo(resolvedSourcePath), createdNew: false));
                    }

                    break;

                case NfsPathKind.Directory:
                    Directory.CreateDirectory(resolvedSourcePath);
                    break;

                default:
                    throw new NotSupportedException("The local filesystem does not support creating path kind '" + request.PathKind.ToString() + "'.");
            }

            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.ParentDirectorySourcePath, parentBefore);
            return Task.FromResult(new NfsCreatePathResponse(GetPathInfo(resolvedSourcePath), createdNew: true));
        }

        /// <summary>
        /// Creates a new host-local symbolic link beneath a directory path.
        /// </summary>
        /// <param name="request">Request context for the symbolic-link-create operation.</param>
        /// <returns>The create result for the supplied parent path, entry name, and symbolic-link target.</returns>
        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            RequireRepresentableEntryName(request.EntryName);
            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.ParentDirectorySourcePath);
            string resolvedSourcePath = Path.Combine(request.ParentDirectorySourcePath, request.EntryName);
            if (LocalNfsFileSystemNoFollow.EntryExists(resolvedSourcePath))
            {
                return Task.FromResult(new NfsCreateSymbolicLinkResponse(GetPathInfo(resolvedSourcePath), createdNew: false));
            }

            DateTime? parentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.ParentDirectorySourcePath);
            if (Directory.Exists(request.TargetPath))
            {
                Directory.CreateSymbolicLink(resolvedSourcePath, request.TargetPath);
            }
            else
            {
                File.CreateSymbolicLink(resolvedSourcePath, request.TargetPath);
            }

            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.ParentDirectorySourcePath, parentBefore);
            return Task.FromResult(new NfsCreateSymbolicLinkResponse(GetPathInfo(resolvedSourcePath), createdNew: true));
        }

        /// <summary>
        /// Creates a named pipe, a socket or a device beneath a directory path, on Linux and macOS hosts. A socket is created
        /// by binding a Unix domain socket to the name and closing it. Creating a device needs the privilege to call
        /// <c>mknod</c> (root on macOS and, outside a user namespace, on Linux).
        /// </summary>
        /// <param name="request">Request context for the special-file create operation.</param>
        /// <returns>The create result for the supplied parent path and entry name.</returns>
        /// <exception cref="NotSupportedException">
        /// The host is not Linux or macOS, or the server process lacks the privilege to create a device.
        /// </exception>
        public Task<NfsCreatePathResponse> CreateSpecialFileAsync(NfsCreateSpecialFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            RequireRepresentableEntryName(request.EntryName);
            string resolvedSourcePath = Path.Combine(request.ParentDirectorySourcePath, request.EntryName);
            NfsPathInfo existingPathInfo = GetPathInfo(resolvedSourcePath);
            if (existingPathInfo.Exists)
            {
                return Task.FromResult(new NfsCreatePathResponse(existingPathInfo, createdNew: false));
            }

            LocalNfsFileSystemSpecialFiles.Create(
                request.ParentDirectorySourcePath,
                request.EntryName,
                request.SpecialFileKind,
                request.DeviceMajor,
                request.DeviceMinor);
            return Task.FromResult(new NfsCreatePathResponse(GetPathInfo(resolvedSourcePath), createdNew: true));
        }

        /// <summary>
        /// Creates a new host-local hard link beneath a directory path.
        /// </summary>
        /// <param name="request">Request context for the hard-link-create operation.</param>
        /// <returns>The create result for the supplied source path, destination parent path, and destination entry name.</returns>
        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            RequireRepresentableEntryName(request.DestinationEntryName);
            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.DestinationParentDirectorySourcePath);
            string linkPath = Path.Combine(request.DestinationParentDirectorySourcePath, request.DestinationEntryName);
            NfsPathInfo sourcePathInfo = GetPathInfo(request.SourcePath);
            if (sourcePathInfo.Kind != NfsPathKind.File
                && sourcePathInfo.Kind != NfsPathKind.SymbolicLink
                && !sourcePathInfo.SpecialFileKind.HasValue)
            {
                // LocalNfsFileSystemHardLinks.Create uses linkat without AT_SYMLINK_FOLLOW, so a symbolic link source is
                // linked itself, never its target (RFC 7530 16.9 LINK applies to any non-directory object).
                throw new FileNotFoundException("The hard-link source does not exist or is a directory.", request.SourcePath);
            }

            DateTime? parentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.DestinationParentDirectorySourcePath);
            LocalNfsFileSystemHardLinks.Create(request.SourcePath, linkPath);
            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.DestinationParentDirectorySourcePath, parentBefore);
            return Task.FromResult(new NfsCreateHardLinkResponse(GetPathInfo(request.SourcePath), GetPathInfo(linkPath)));
        }

        /// <summary>
        /// Deletes a host-local filesystem entry beneath a directory path.
        /// </summary>
        /// <param name="request">Request context for the delete operation.</param>
        /// <returns>The delete result for the supplied parent path, entry name, and expected kind.</returns>
        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            string resolvedSourcePath = Path.Combine(request.ParentDirectorySourcePath, request.EntryName);
            if (!IsRepresentableEntryName(request.EntryName))
            {
                throw new FileNotFoundException("The entry name cannot exist on this host file system.", resolvedSourcePath);
            }

            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.ParentDirectorySourcePath);
            DateTime? parentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.ParentDirectorySourcePath);
            switch (request.PathKind)
            {
                case NfsPathKind.File:
                case NfsPathKind.SymbolicLink:
                case NfsPathKind.Other when GetPathInfo(resolvedSourcePath).SpecialFileKind.HasValue:
                    // File.Exists and File.Delete act on a symbolic link itself, never on its target.
                    if (LocalNfsFileSystemNoFollow.EntryExists(resolvedSourcePath) && !LocalNfsFileSystemNoFollow.IsRealDirectory(resolvedSourcePath))
                    {
                        ClearWindowsReadOnlyAttribute(resolvedSourcePath);
                        File.Delete(resolvedSourcePath);
                    }

                    break;

                case NfsPathKind.Directory:
                    if (LocalNfsFileSystemNoFollow.IsRealDirectory(resolvedSourcePath))
                    {
                        Directory.Delete(resolvedSourcePath);
                    }

                    break;

                default:
                    throw new NotSupportedException("The local filesystem does not support deleting path kind '" + request.PathKind.ToString() + "'.");
            }

            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.ParentDirectorySourcePath, parentBefore);
            return Task.FromResult(new NfsDeletePathResponse(GetPathInfo(resolvedSourcePath)));
        }

        /// <summary>
        /// Renames or moves a host-local filesystem entry between directory paths.
        /// </summary>
        /// <param name="request">Request context for the rename operation.</param>
        /// <returns>The rename result for the supplied source and destination directory paths and entry names.</returns>
        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            string sourceSourcePath = Path.Combine(request.SourceParentDirectorySourcePath, request.SourceEntryName);
            string destinationSourcePath = Path.Combine(request.DestinationParentDirectorySourcePath, request.DestinationEntryName);
            if (!IsRepresentableEntryName(request.SourceEntryName))
            {
                throw new FileNotFoundException("The source entry name cannot exist on this host file system.", sourceSourcePath);
            }

            RequireRepresentableEntryName(request.DestinationEntryName);
            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.SourceParentDirectorySourcePath);
            LocalNfsFileSystemNoFollow.RequireRealDirectory(request.DestinationParentDirectorySourcePath);

            if (string.Equals(
                sourceSourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                destinationSourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            {
                NfsPathInfo currentPathInfo = GetPathInfo(sourceSourcePath);
                return Task.FromResult(new NfsRenamePathResponse(currentPathInfo, currentPathInfo, replacedExistingDestination: false));
            }

            NfsPathInfo sourcePathInfo = GetPathInfo(sourceSourcePath);
            if (!sourcePathInfo.Exists)
            {
                throw new FileNotFoundException("The source path does not exist.", sourceSourcePath);
            }

            NfsPathInfo destinationPathInfo = GetPathInfo(destinationSourcePath);
            bool replacedExistingDestination = destinationPathInfo.Exists;
            DateTime? sourceParentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.SourceParentDirectorySourcePath);
            DateTime? destinationParentBefore = LocalNfsFileSystemDirectoryChanges.Capture(request.DestinationParentDirectorySourcePath);

            switch (request.SourcePathKind)
            {
                case NfsPathKind.File:
                    if (replacedExistingDestination && request.ReplaceExistingDestination && File.Exists(destinationSourcePath))
                    {
                        ClearWindowsReadOnlyAttribute(destinationSourcePath);
                    }

                    File.Move(sourceSourcePath, destinationSourcePath, request.ReplaceExistingDestination);
                    break;

                case NfsPathKind.SymbolicLink:
                case NfsPathKind.Other when sourcePathInfo.SpecialFileKind.HasValue:
                    // RENAME renames the link itself (RFC 8881 18.26). File.Move follows the link to check its source
                    // and refuses a link to a directory as missing.
                    if (replacedExistingDestination && request.ReplaceExistingDestination && File.Exists(destinationSourcePath))
                    {
                        ClearWindowsReadOnlyAttribute(destinationSourcePath);
                    }

                    LocalNfsFileSystemNoFollow.RenameEntry(sourceSourcePath, destinationSourcePath, request.ReplaceExistingDestination);
                    break;

                case NfsPathKind.Directory:
                    if (LocalNfsFileSystemNoFollow.EntryExists(destinationSourcePath) && !LocalNfsFileSystemNoFollow.IsRealDirectory(destinationSourcePath))
                    {
                        throw new IOException("The destination is not a directory.");
                    }

                    if (LocalNfsFileSystemNoFollow.IsRealDirectory(destinationSourcePath))
                    {
                        if (!request.ReplaceExistingDestination)
                        {
                            throw new IOException("The destination directory already exists.");
                        }

                        if (Directory.GetFileSystemEntries(destinationSourcePath).Length > 0)
                        {
                            throw new IOException("The destination directory is not empty.");
                        }

                        Directory.Delete(destinationSourcePath);
                    }

                    Directory.Move(sourceSourcePath, destinationSourcePath);
                    break;

                default:
                    throw new NotSupportedException("The local filesystem does not support renaming path kind '" + request.SourcePathKind.ToString() + "'.");
            }

            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.SourceParentDirectorySourcePath, sourceParentBefore);
            LocalNfsFileSystemDirectoryChanges.EnsureAdvanced(request.DestinationParentDirectorySourcePath, destinationParentBefore);
            return Task.FromResult(
                new NfsRenamePathResponse(
                    GetPathInfo(sourceSourcePath),
                    GetPathInfo(destinationSourcePath),
                    replacedExistingDestination));
        }

        /// <summary>
        /// Applies size, timestamp, and mode changes to a host-local path.
        /// On Unix-like hosts the mode is applied with <see cref="File.SetUnixFileMode(string, UnixFileMode)"/>.
        /// On Windows only the owner-write bit of a file's mode is persisted, as the read-only attribute; Windows directories
        /// accept modes that keep the owner write bit (a no-op) and reject modes that remove it. Numeric owner and group changes are not supported by the built-in local
        /// file system unless they match the reported owner (<c>0</c>).
        /// </summary>
        /// <param name="request">Request context for the attribute update.</param>
        /// <returns>The path information observed after the update was applied.</returns>
        /// <exception cref="FileNotFoundException">Thrown when the source path does not exist.</exception>
        /// <exception cref="NotSupportedException">Thrown when a requested change cannot be represented by the host file system.</exception>
        public Task<NfsSetAttributesResponse> SetAttributesAsync(NfsSetAttributesRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            string sourcePath = request.SourcePath;
            if (_RetainedFiles.TryGet(sourcePath, out LocalNfsRetainedFile retained))
            {
                return Task.FromResult(LocalNfsFileSystemRetainedFiles.SetAttributes(retained, request));
            }

            NfsPathInfo pathInfo = GetPathInfo(sourcePath);
            if (!pathInfo.Exists)
            {
                throw new FileNotFoundException("The source path does not exist.", sourcePath);
            }

            if ((request.UserId.HasValue && request.UserId.Value != 0U)
                || (request.GroupId.HasValue && request.GroupId.Value != 0U))
            {
                throw new NotSupportedException("The built-in local file system does not support changing the numeric owner or group.");
            }

            if (request.Size.HasValue)
            {
                if (pathInfo.Kind != NfsPathKind.File)
                {
                    throw new NotSupportedException("Only regular files can be resized.");
                }

                long newLength = checked((long)request.Size.Value);
                using (FileStream stream = LocalNfsFileSystemOwnerOverride.OpenRegularFile(sourcePath, FileAccess.Write, request.Caller)
                    ?? throw new FileNotFoundException("The source path is no longer a regular file.", sourcePath))
                {
                    stream.SetLength(newLength);
                    stream.Flush(flushToDisk: true);
                }
            }

            if (request.Mode.HasValue)
            {
                ApplyMode(sourcePath, pathInfo.Kind, request.Mode.Value & 0xFFFU);
            }

            bool isDirectory = pathInfo.Kind == NfsPathKind.Directory;
            if (request.AccessTimeUtc.HasValue)
            {
                if (isDirectory)
                {
                    Directory.SetLastAccessTimeUtc(sourcePath, request.AccessTimeUtc.Value.UtcDateTime);
                }
                else
                {
                    File.SetLastAccessTimeUtc(sourcePath, request.AccessTimeUtc.Value.UtcDateTime);
                }
            }

            if (request.ModificationTimeUtc.HasValue)
            {
                if (isDirectory)
                {
                    Directory.SetLastWriteTimeUtc(sourcePath, request.ModificationTimeUtc.Value.UtcDateTime);
                }
                else
                {
                    File.SetLastWriteTimeUtc(sourcePath, request.ModificationTimeUtc.Value.UtcDateTime);
                }
            }

            return Task.FromResult(new NfsSetAttributesResponse(GetPathInfo(sourcePath)));
        }

        /// <summary>
        /// Keeps a regular file that clients hold open readable and writable after the server removes it or replaces it
        /// by a rename: the file stays open, so its data lives on after its last name is gone, as on Linux and macOS. The
        /// retained source path is a name directly under the file system root that has no directory entry; every
        /// operation of this file system on it acts on the open file. On Windows no file is retained.
        /// </summary>
        /// <param name="request">The file to keep.</param>
        /// <returns>The retained source path, or a response without one when the file cannot be kept.</returns>
        public Task<NfsRetainRemovedFileResponse> RetainRemovedFileAsync(NfsRetainRemovedFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            string? retainedPath = _RetainedFiles.Retain(request.SourcePath);
            return Task.FromResult(retainedPath is null ? new NfsRetainRemovedFileResponse() : new NfsRetainRemovedFileResponse(retainedPath));
        }

        /// <summary>
        /// Closes a retained file. Its storage is freed when no other name refers to it.
        /// </summary>
        /// <param name="request">The retained file to release.</param>
        /// <returns>A completed task.</returns>
        public Task ReleaseRemovedFileAsync(NfsReleaseRemovedFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            _RetainedFiles.Release(request.RetainedSourcePath);
            return Task.CompletedTask;
        }

        internal int RetainedFileCount => _RetainedFiles.Count;

        internal bool IsRetainedPath(string sourcePath)
        {
            return _RetainedFiles.TryGet(sourcePath, out _);
        }

        /// <summary>
        /// Determines whether an NFS entry name can be stored verbatim by the host file system.
        /// On Windows, names that end with a space or a dot are silently trimmed by the OS, names containing
        /// <c>&lt; &gt; : " | ? *</c>, a backslash, or control characters are invalid or address alternate data streams, and
        /// reserved device names (CON, PRN, AUX, NUL, COM1-COM9, LPT1-LPT9, with or without an extension) do not name files;
        /// all of those would alias a different entry, so they are rejected rather than silently remapped.
        /// On other hosts only names containing <c>/</c> or NUL are rejected.
        /// </summary>
        internal static bool IsRepresentableEntryName(string entryName)
        {
            if (string.IsNullOrEmpty(entryName)
                || string.Equals(entryName, ".", StringComparison.Ordinal)
                || string.Equals(entryName, "..", StringComparison.Ordinal)
                || entryName.IndexOf('/') >= 0
                || entryName.IndexOf('\0') >= 0)
            {
                return false;
            }

            if (!OperatingSystem.IsWindows())
            {
                return true;
            }

            char last = entryName[entryName.Length - 1];
            if (last == ' ' || last == '.')
            {
                return false;
            }

            foreach (char character in entryName)
            {
                if (character < ' ' || character == '<' || character == '>' || character == ':' || character == '"'
                    || character == '|' || character == '?' || character == '*' || character == '\\')
                {
                    return false;
                }
            }

            string stem = entryName;
            int dotIndex = stem.IndexOf('.');
            if (dotIndex >= 0)
            {
                stem = stem.Substring(0, dotIndex);
            }

            stem = stem.TrimEnd(' ');
            if (stem.Length == 3)
            {
                return !(string.Equals(stem, "CON", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stem, "PRN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stem, "AUX", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stem, "NUL", StringComparison.OrdinalIgnoreCase));
            }

            if (stem.Length == 4
                && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && stem[3] >= '1' && stem[3] <= '9')
            {
                return false;
            }

            return true;
        }

        private static void RequireRepresentableEntryName(string entryName)
        {
            if (!IsRepresentableEntryName(entryName))
            {
                throw new ArgumentException(
                    "The entry name '" + entryName + "' cannot be stored verbatim by the host file system (for example, Windows trims trailing spaces and dots and reserves some characters and device names).",
                    nameof(entryName));
            }
        }

        private static void ClearWindowsReadOnlyAttribute(string sourcePath)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            FileAttributes attributes = File.GetAttributes(sourcePath);
            if ((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
            {
                File.SetAttributes(sourcePath, attributes & ~FileAttributes.ReadOnly);
            }
        }

        private static void ApplyMode(string sourcePath, NfsPathKind pathKind, uint mode)
        {
            if (!OperatingSystem.IsWindows())
            {
                if (pathKind == NfsPathKind.SymbolicLink)
                {
                    // A symbolic link has no permission bits of its own on Linux (they are always 0777) and chmod
                    // follows the link, so applying the mode would change the target or fail on a dangling link.
                    // The mode is accepted and ignored, as Linux and its NFS server do.
                    return;
                }

                File.SetUnixFileMode(sourcePath, (UnixFileMode)mode);
                return;
            }

            if (pathKind != NfsPathKind.File)
            {
                if ((mode & OwnerWriteBit) != 0)
                {
                    // Windows directories are always owner-writable; a mode that keeps the owner write bit is representable.
                    return;
                }

                throw new NotSupportedException("Removing owner write permission from a directory or symbolic link is not supported on Windows hosts.");
            }

            FileAttributes attributes = File.GetAttributes(sourcePath);
            FileAttributes updatedAttributes = (mode & OwnerWriteBit) == 0
                ? attributes | FileAttributes.ReadOnly
                : attributes & ~FileAttributes.ReadOnly;
            if (updatedAttributes != attributes)
            {
                File.SetAttributes(sourcePath, updatedAttributes);
            }
        }

        private static uint? GetMode(FileSystemInfo fileSystemInfo, bool isDirectory, bool isSymbolicLink)
        {
            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    return (uint)fileSystemInfo.UnixFileMode & 0xFFFU;
                }

                if (!isDirectory && !isSymbolicLink && (fileSystemInfo.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    return DefaultFileMode & ~WritePermissionBits;
                }

                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (PlatformNotSupportedException)
            {
                return null;
            }
        }

        private static NfsPathInfo GetPathInfo(string sourcePath)
        {
            if (TryGetAttributes(sourcePath, out FileAttributes attributes))
            {
                bool isSymbolicLink = (attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
                bool isDirectory = (attributes & FileAttributes.Directory) == FileAttributes.Directory;

                // RFC 7530 5.8.1.4 and RFC 1813 2.3.5: the change attribute follows st_ctime where the host has one,
                // so a chmod or chown also changes it.
                bool statted = LocalNfsFileSystemHardLinks.TryReadStat(
                    sourcePath,
                    out uint linkCount,
                    out ulong fileId,
                    out DateTimeOffset statChangeTimeUtc,
                    out uint fileMode);
                DateTimeOffset? changeTimeUtc = statted ? statChangeTimeUtc : null;

                if (isSymbolicLink)
                {
                    FileSystemInfo fileSystemInfo = CreateFileSystemInfo(sourcePath, isDirectory);
                    string targetPath = fileSystemInfo.LinkTarget ?? string.Empty;
                    return new NfsPathInfo(
                        sourcePath,
                        NfsPathKind.SymbolicLink,
                        (ulong)Encoding.UTF8.GetByteCount(targetPath),
                        CreateAccessTime(fileSystemInfo),
                        CreateModificationTime(fileSystemInfo),
                        changeTimeUtc ?? CreateChangeTime(fileSystemInfo),
                        GetMode(fileSystemInfo, isDirectory, isSymbolicLink: true))
                    {
                        LinkCount = statted ? linkCount : null,
                        FileId = statted ? fileId : null,
                    };
                }

                if (isDirectory)
                {
                    DirectoryInfo directoryInfo = new DirectoryInfo(sourcePath);
                    return new NfsPathInfo(
                        sourcePath,
                        NfsPathKind.Directory,
                        0,
                        CreateAccessTime(directoryInfo),
                        CreateModificationTime(directoryInfo),
                        changeTimeUtc ?? CreateChangeTime(directoryInfo),
                        GetMode(directoryInfo, isDirectory: true, isSymbolicLink: false))
                    {
                        LinkCount = statted ? linkCount : null,
                        FileId = statted ? fileId : null,
                    };
                }

                FileInfo fileInfo = new FileInfo(sourcePath);

                // .NET reports a named pipe, a socket or a device as a regular file; st_mode tells them apart.
                NfsSpecialFileKind? specialFileKind = statted ? LocalNfsFileSystemSpecialFiles.FromFileMode(fileMode) : null;
                if (specialFileKind.HasValue)
                {
                    return new NfsPathInfo(
                        sourcePath,
                        NfsPathKind.Other,
                        0,
                        CreateAccessTime(fileInfo),
                        CreateModificationTime(fileInfo),
                        changeTimeUtc ?? CreateChangeTime(fileInfo),
                        fileMode & 0xFFFU)
                    {
                        LinkCount = linkCount,
                        FileId = fileId,
                        SpecialFileKind = specialFileKind,
                    };
                }

                return new NfsPathInfo(
                    sourcePath,
                    NfsPathKind.File,
                    (ulong)fileInfo.Length,
                    CreateAccessTime(fileInfo),
                    CreateModificationTime(fileInfo),
                    changeTimeUtc ?? CreateChangeTime(fileInfo),
                    GetMode(fileInfo, isDirectory: false, isSymbolicLink: false))
                {
                    LinkCount = statted ? linkCount : null,
                    FileId = statted ? fileId : null,
                };
            }

            return new NfsPathInfo(sourcePath, NfsPathKind.Missing);
        }

        private static bool TryGetAttributes(string sourcePath, out FileAttributes attributes)
        {
            try
            {
                attributes = File.GetAttributes(sourcePath);
                return true;
            }
            catch (IOException)
            {
                attributes = default;
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                attributes = default;
                return false;
            }
        }

        private static FileSystemInfo CreateFileSystemInfo(string sourcePath)
        {
            bool isDirectory = TryGetAttributes(sourcePath, out FileAttributes attributes)
                && (attributes & FileAttributes.Directory) == FileAttributes.Directory;
            return CreateFileSystemInfo(sourcePath, isDirectory);
        }

        private static FileSystemInfo CreateFileSystemInfo(string sourcePath, bool isDirectory)
        {
            return isDirectory
                ? new DirectoryInfo(sourcePath)
                : new FileInfo(sourcePath);
        }

        private static DateTimeOffset CreateAccessTime(FileSystemInfo fileSystemInfo)
        {
            return NormalizeTimestamp(fileSystemInfo.LastAccessTimeUtc);
        }

        private static DateTimeOffset CreateModificationTime(FileSystemInfo fileSystemInfo)
        {
            return NormalizeTimestamp(fileSystemInfo.LastWriteTimeUtc);
        }

        private static DateTimeOffset CreateChangeTime(FileSystemInfo fileSystemInfo)
        {
            DateTime latestKnownMetadataTimeUtc =
                fileSystemInfo.LastWriteTimeUtc >= fileSystemInfo.CreationTimeUtc
                    ? fileSystemInfo.LastWriteTimeUtc
                    : fileSystemInfo.CreationTimeUtc;

            return NormalizeTimestamp(latestKnownMetadataTimeUtc);
        }

        private static DateTimeOffset NormalizeTimestamp(DateTime timestampUtc)
        {
            DateTime normalizedTimestampUtc = timestampUtc.Kind == DateTimeKind.Utc
                ? timestampUtc
                : timestampUtc.ToUniversalTime();

            if (normalizedTimestampUtc < DateTime.UnixEpoch)
            {
                normalizedTimestampUtc = DateTime.UnixEpoch;
            }

            return new DateTimeOffset(DateTime.SpecifyKind(normalizedTimestampUtc, DateTimeKind.Utc));
        }
    }
}
