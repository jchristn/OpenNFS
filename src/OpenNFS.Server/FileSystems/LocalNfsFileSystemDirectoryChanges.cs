namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.IO;

    /// <summary>
    /// Makes the change attribute of a directory advance on every entry change the server makes on Windows.
    /// </summary>
    /// <remarks>
    /// RFC 7530 5.8.1.4 and RFC 8881 5.8.1.4 require the change attribute to differ whenever the object changed, and
    /// change_info4 (RFC 7530 3.3.3) reports it before and after a CREATE, LINK, REMOVE or RENAME. On Windows the
    /// change attribute of <see cref="LocalNfsFileSystem"/> follows the directory's last write time, which NTFS takes
    /// from the system clock tick (about 15.6 ms by default), so two entry changes within one tick left it unchanged.
    /// After such a change, a last write time that did not advance is set 100 ns past its value before the change. On
    /// Linux and macOS nothing is done: the change attribute follows st_ctime there. Thread safe.
    /// </remarks>
    internal static class LocalNfsFileSystemDirectoryChanges
    {
        /// <summary>
        /// Reads a directory's last write time before an entry change, on Windows; null on other hosts or on failure.
        /// </summary>
        internal static DateTime? Capture(string directoryPath)
        {
            if (!OperatingSystem.IsWindows())
            {
                return null;
            }

            return TryReadLastWrite(directoryPath);
        }

        /// <summary>
        /// After an entry change, moves the directory's last write time past <paramref name="before"/> when it did not
        /// advance. Does nothing when <paramref name="before"/> is null.
        /// </summary>
        internal static void EnsureAdvanced(string directoryPath, DateTime? before)
        {
            if (!before.HasValue || !OperatingSystem.IsWindows())
            {
                return;
            }

            DateTime? after = TryReadLastWrite(directoryPath);
            if (!after.HasValue || after.Value > before.Value)
            {
                return;
            }

            try
            {
                Directory.SetLastWriteTimeUtc(directoryPath, before.Value.AddTicks(1));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static DateTime? TryReadLastWrite(string directoryPath)
        {
            try
            {
                return Directory.Exists(directoryPath) ? Directory.GetLastWriteTimeUtc(directoryPath) : null;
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
    }
}
