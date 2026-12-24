namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Host calls of <see cref="LocalNfsFileSystem"/> that never follow a symbolic link in the last component of a path,
    /// or use a symbolic link as a directory: a link inside an export may point anywhere on the host, and the server
    /// must not read, write, create, rename, or remove through it. The server keeps each handle's parent inside its
    /// export (see <c>NfsExportConfinement</c>); these checks cover the last component and the directory a name is
    /// combined with.
    /// </summary>
    internal static class LocalNfsFileSystemNoFollow
    {
        private const int UnixErrorNotPermitted = 1;
        private const int UnixErrorNotFound = 2;
        private const int UnixErrorAccessDenied = 13;
        private const int WindowsErrorFileNotFound = 2;
        private const int WindowsErrorPathNotFound = 3;
        private const int WindowsErrorAccessDenied = 5;
        private const uint WindowsMoveFileReplaceExisting = 0x1U;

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

        /// <summary>
        /// Renames an entry itself, never the object a symbolic link points to (RFC 8881 18.26: RENAME renames the
        /// link). <see cref="File.Move(string, string, bool)"/> follows a link to check that its source is a file, so it
        /// refuses a link to a directory as missing; this uses rename(2) on Linux and macOS and MoveFileExW on Windows,
        /// neither of which follows a link in either path.
        /// </summary>
        /// <exception cref="FileNotFoundException">Thrown when the source is missing.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the host denied the rename.</exception>
        /// <exception cref="IOException">Thrown when the destination exists and may not be replaced, or the host call failed.</exception>
        internal static void RenameEntry(string sourcePath, string destinationPath, bool replaceExistingDestination)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            ArgumentException.ThrowIfNullOrEmpty(destinationPath);
            if (!EntryExists(sourcePath))
            {
                throw new FileNotFoundException("The source path does not exist.", sourcePath);
            }

            if (!replaceExistingDestination && EntryExists(destinationPath))
            {
                throw new IOException("The destination '" + destinationPath + "' already exists.");
            }

            if (OperatingSystem.IsWindows())
            {
                uint flags = replaceExistingDestination ? WindowsMoveFileReplaceExisting : 0U;
                if (!MoveFileExW(sourcePath, destinationPath, flags))
                {
                    int error = Marshal.GetLastWin32Error();
                    throw error switch
                    {
                        WindowsErrorFileNotFound or WindowsErrorPathNotFound => new FileNotFoundException("The source path does not exist.", sourcePath),
                        WindowsErrorAccessDenied => new UnauthorizedAccessException("The host denied renaming '" + sourcePath + "' to '" + destinationPath + "'."),
                        _ => new IOException("Renaming '" + sourcePath + "' to '" + destinationPath + "' failed with Windows error " + error.ToString(CultureInfo.InvariantCulture) + "."),
                    };
                }

                return;
            }

            if (rename(sourcePath, destinationPath) != 0)
            {
                int errno = Marshal.GetLastWin32Error();
                throw errno switch
                {
                    UnixErrorNotFound => new FileNotFoundException("The source path does not exist.", sourcePath),
                    UnixErrorNotPermitted or UnixErrorAccessDenied => new UnauthorizedAccessException("The host denied renaming '" + sourcePath + "' to '" + destinationPath + "'."),
                    _ => new IOException("Renaming '" + sourcePath + "' to '" + destinationPath + "' failed with errno " + errno.ToString(CultureInfo.InvariantCulture) + ".", errno),
                };
            }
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

        [DllImport("libc", EntryPoint = "rename", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int rename(string oldPath, string newPath);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);
    }
}
