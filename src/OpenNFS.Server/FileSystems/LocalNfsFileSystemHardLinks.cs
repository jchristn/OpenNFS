namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Creates hard links through the host operating system, which .NET does not expose directly.
    /// </summary>
    internal static class LocalNfsFileSystemHardLinks
    {
        private const int ErrorNotPermitted = 1;
        private const int ErrorNoEntry = 2;
        private const int ErrorAccessDenied = 13;
        private const int ErrorExists = 17;
        private const int ErrorCrossDevice = 18;
        private const int ErrorNotSupported = 95;
        private const int MacOsErrorNotSupported = 45;
        private const int StatBufferSize = 256;

        internal static void Create(string existingPath, string linkPath)
        {
            ArgumentException.ThrowIfNullOrEmpty(existingPath);
            ArgumentException.ThrowIfNullOrEmpty(linkPath);
            if (OperatingSystem.IsWindows())
            {
                if (!CreateHardLinkW(linkPath, existingPath, IntPtr.Zero))
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new IOException("Creating the hard link failed: " + new Win32Exception(error).Message, error);
                }

                return;
            }

            if (link(existingPath, linkPath) == 0)
            {
                return;
            }

            int errno = Marshal.GetLastWin32Error();
            switch (errno)
            {
                case ErrorNoEntry:
                    throw new FileNotFoundException("The hard-link source or destination directory does not exist.", existingPath);
                case ErrorNotPermitted:
                case ErrorAccessDenied:
                    throw new UnauthorizedAccessException("The host denied creating the hard link.");
                case ErrorExists:
                    throw new IOException("The hard-link destination already exists.", errno);
                case ErrorCrossDevice:
                    throw new IOException("Hard links cannot cross file systems.", errno);
                case ErrorNotSupported:
                case MacOsErrorNotSupported:
                    throw new NotSupportedException("The host file system does not support hard links.");
                default:
                    throw new IOException("Creating the hard link failed with errno " + errno.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".", errno);
            }
        }

        /// <summary>
        /// Reads st_nlink with lstat on Linux and macOS. Returns null on other hosts or when the call is unavailable.
        /// </summary>
        internal static uint? TryGetLinkCount(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return null;
            }

            byte[] buffer = new byte[StatBufferSize];
            try
            {
                int result;
                if (OperatingSystem.IsMacOS())
                {
                    result = RuntimeInformation.ProcessArchitecture == Architecture.X64
                        ? lstat_inode64(path, buffer)
                        : lstat(path, buffer);
                    if (result != 0)
                    {
                        return null;
                    }

                    // struct stat (64-bit inode): st_dev int32, st_mode uint16, st_nlink uint16.
                    return BitConverter.ToUInt16(buffer, 6);
                }

                if (!OperatingSystem.IsLinux())
                {
                    return null;
                }

                result = lstat(path, buffer);
                if (result != 0)
                {
                    return null;
                }

                // x86_64: st_dev, st_ino, then a 64-bit st_nlink; the generic layout (arm64) has st_mode before a 32-bit st_nlink.
                if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                {
                    return (uint)Math.Min(BitConverter.ToUInt64(buffer, 16), uint.MaxValue);
                }

                if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                {
                    return BitConverter.ToUInt32(buffer, 20);
                }

                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            catch (DllNotFoundException)
            {
                return null;
            }
        }

        [DllImport("libc", EntryPoint = "lstat", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int lstat(string path, byte[] buffer);

        [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int lstat_inode64(string path, byte[] buffer);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int link(string existingPath, string linkPath);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);
    }
}
