namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.IO;

    /// <summary>
    /// Owner override for <see cref="LocalNfsFileSystem"/> reads and writes. RFC 1813 Section 4.4 (and RFC 1094 before
    /// it): a UNIX process that opened a file for writing keeps writing after it changes the mode to forbid that, so "the
    /// server's permission checking algorithm should allow the owner of a file to access it regardless of the permission
    /// setting". The built-in file system reports no owner of its own (NFSv3 attributes carry uid 0 for every object),
    /// so an AUTH_SYS caller with uid 0 is the owner the client sees. When the host refuses the server process because
    /// of the mode bits, the owner bits the operation needs are granted for the time it takes to open the file, and the
    /// original mode is put back on the opened file itself.
    /// </summary>
    internal static class LocalNfsFileSystemOwnerOverride
    {
        /// <summary>The uid the built-in file system reports as every object's owner.</summary>
        internal const uint ReportedOwnerUid = 0U;

        private static readonly object _Gate = new object();

        /// <summary>
        /// Opens a regular file as <see cref="LocalNfsFileSystemNoFollow.OpenRegularFile"/> does; when the host refuses
        /// it and the caller is the reported owner, opens it with owner override. Returns null when the path does not
        /// name a regular file.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="access">The access the operation needs.</param>
        /// <param name="caller">The caller of the operation, or null.</param>
        /// <returns>The opened file, or null.</returns>
        /// <exception cref="UnauthorizedAccessException">The host refused the open and the caller is not the owner.</exception>
        internal static FileStream? OpenRegularFile(string path, FileAccess access, NfsCallerContext? caller)
        {
            try
            {
                return LocalNfsFileSystemNoFollow.OpenRegularFile(path, access);
            }
            catch (UnauthorizedAccessException) when (IsOwner(caller))
            {
                FileStream? stream = OpenWithOwnerBits(path, access);
                if (stream is null)
                {
                    throw;
                }

                return stream;
            }
        }

        private static bool IsOwner(NfsCallerContext? caller)
        {
            return !OperatingSystem.IsWindows()
                && caller?.AuthFlavor == NfsAuthFlavor.Sys
                && caller.AuthSys?.Uid == ReportedOwnerUid;
        }

        private static FileStream? OpenWithOwnerBits(string path, FileAccess access)
        {
            if (OperatingSystem.IsWindows())
            {
                return null;
            }

            UnixFileMode needed = UnixFileMode.None;
            if ((access & FileAccess.Read) != 0)
            {
                needed |= UnixFileMode.UserRead;
            }

            if ((access & FileAccess.Write) != 0)
            {
                needed |= UnixFileMode.UserWrite;
            }

            lock (_Gate)
            {
                // The mode is read and changed only for the regular file the path names now (lstat, no link followed),
                // and it is put back through the opened descriptor, so a symbolic link swapped in never gets a mode.
                if (!LocalNfsFileSystemNoFollow.IsRegularFile(path)
                    || !LocalNfsFileSystemHardLinks.TryReadStat(path, out _, out ulong fileId, out _, out uint fileMode))
                {
                    return null;
                }

                UnixFileMode original = (UnixFileMode)(fileMode & 0xFFFU);
                if ((original & needed) == needed)
                {
                    return null;
                }

                try
                {
                    File.SetUnixFileMode(path, original | needed);
                }
                catch (UnauthorizedAccessException)
                {
                    // The server process does not own the file, so it cannot override its mode.
                    return null;
                }
                catch (IOException)
                {
                    return null;
                }

                FileStream? stream = null;
                try
                {
                    stream = LocalNfsFileSystemNoFollow.OpenRegularFile(path, access);
                    return stream;
                }
                catch (UnauthorizedAccessException)
                {
                    return null;
                }
                finally
                {
                    if (stream is not null)
                    {
                        File.SetUnixFileMode(stream.SafeFileHandle, original);
                    }
                    else if (LocalNfsFileSystemHardLinks.TryReadStat(path, out _, out ulong currentId) && currentId == fileId)
                    {
                        File.SetUnixFileMode(path, original);
                    }
                }
            }
        }
    }
}
