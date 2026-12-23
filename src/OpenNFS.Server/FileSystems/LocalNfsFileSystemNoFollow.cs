namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.IO;

    /// <summary>
    /// Host calls of <see cref="LocalNfsFileSystem"/> that never follow a symbolic link in the last component of a path,
    /// or use a symbolic link as a directory: a link inside an export may point anywhere on the host, and the server
    /// must not read, write, create, rename, or remove through it. The server keeps each handle's parent inside its
    /// export (see <c>NfsExportConfinement</c>); these checks cover the last component and the directory a name is
    /// combined with.
    /// </summary>
    internal static class LocalNfsFileSystemNoFollow
    {
        /// <summary>
        /// Reports whether the path names a directory itself (not a symbolic link to one), without following a link.
        /// </summary>
        internal static bool IsRealDirectory(string path)
        {
            return TryGetAttributes(path, out FileAttributes attributes)
                && (attributes & FileAttributes.Directory) == FileAttributes.Directory
                && (attributes & FileAttributes.ReparsePoint) == 0;
        }

        /// <summary>
        /// Reports whether the path names a regular file itself (not a symbolic link to one), without following a link.
        /// </summary>
        internal static bool IsRegularFile(string path)
        {
            return TryGetAttributes(path, out FileAttributes attributes)
                && (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
        }

        /// <summary>
        /// Reports whether any entry, including a dangling symbolic link, has the path, without following a link.
        /// </summary>
        internal static bool EntryExists(string path)
        {
            return TryGetAttributes(path, out _);
        }

        /// <summary>
        /// Requires a directory a name is combined with to be a directory itself, not a symbolic link.
        /// </summary>
        /// <exception cref="DirectoryNotFoundException">Thrown when it is missing, not a directory, or a symbolic link.</exception>
        internal static void RequireRealDirectory(string path)
        {
            if (!IsRealDirectory(path))
            {
                throw new DirectoryNotFoundException("The directory '" + path + "' does not exist, is not a directory, or is a symbolic link; it is not followed.");
            }
        }

        /// <summary>
        /// Opens a regular file without following a symbolic link: the path must name a regular file, and on Linux and
        /// macOS the opened file must be the object the path named when it was checked (same device and inode), so a
        /// link swapped in between the check and the open is refused. Returns null when the path does not name a regular
        /// file.
        /// </summary>
        internal static FileStream? OpenRegularFile(string path, FileAccess access)
        {
            if (!IsRegularFile(path))
            {
                return null;
            }

            bool before = LocalNfsFileSystemHardLinks.TryReadStat(path, out _, out ulong fileIdBefore);
            FileStream stream = new FileStream(path, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);
            if (OperatingSystem.IsWindows() || !before)
            {
                return stream;
            }

            if (!LocalNfsFileSystemHardLinks.TryReadStat(stream.SafeFileHandle, out _, out ulong fileIdOpened)
                || fileIdOpened != fileIdBefore
                || !IsRegularFile(path))
            {
                stream.Dispose();
                return null;
            }

            return stream;
        }

        private static bool TryGetAttributes(string path, out FileAttributes attributes)
        {
            try
            {
                // File.GetAttributes does not follow a symbolic link: a link, also a dangling one, reports ReparsePoint.
                attributes = File.GetAttributes(path);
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
            catch (ArgumentException)
            {
                attributes = default;
                return false;
            }
        }
    }
}
