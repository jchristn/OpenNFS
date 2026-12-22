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
        private const int InodeOffset = 8;
        private const ulong DeviceMixMultiplier = 0x9E3779B97F4A7C15UL;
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
        /// Reads the object's number with lstat on Linux and macOS: st_ino mixed with st_dev, so objects on different devices
        /// under one export do not share a number. Returns null on other hosts or when the call is unavailable.
        /// </summary>
        internal static ulong? TryGetFileId(string path)
        {
            return TryReadStat(path, out _, out ulong fileId) ? fileId : null;
        }

        /// <summary>
        /// Reads the link count and the object's number (see <see cref="TryGetFileId"/>) with one lstat call.
        /// </summary>
        internal static bool TryReadStat(string path, out uint linkCount, out ulong fileId)
        {
            linkCount = 0;
            fileId = 0;
            if (OperatingSystem.IsWindows())
            {
                return false;
            }

            byte[] buffer = new byte[StatBufferSize];
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    int result = RuntimeInformation.ProcessArchitecture == Architecture.X64
                        ? lstat_inode64(path, buffer)
                        : lstat(path, buffer);
                    if (result != 0)
                    {
                        return false;
                    }

                    // struct stat (64-bit inode): st_dev int32, st_mode uint16, st_nlink uint16, st_ino uint64.
                    linkCount = BitConverter.ToUInt16(buffer, 6);
                    fileId = MixFileId(BitConverter.ToUInt32(buffer, 0), BitConverter.ToUInt64(buffer, InodeOffset));
                    return true;
                }

                if (!OperatingSystem.IsLinux())
                {
                    return false;
                }

                if (lstat(path, buffer) != 0)
                {
                    return false;
                }

                // Both layouts start with a 64-bit st_dev and a 64-bit st_ino. x86_64 then has a 64-bit st_nlink; the
                // generic layout (arm64) has st_mode before a 32-bit st_nlink.
                if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                {
                    linkCount = (uint)Math.Min(BitConverter.ToUInt64(buffer, 16), uint.MaxValue);
                }
                else if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                {
                    linkCount = BitConverter.ToUInt32(buffer, 20);
                }
                else
                {
                    return false;
                }

                fileId = MixFileId(BitConverter.ToUInt64(buffer, 0), BitConverter.ToUInt64(buffer, InodeOffset));
                return true;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
        }

        private static ulong MixFileId(ulong device, ulong inode)
        {
            // The inode alone for the common single-device export; another device's objects are moved away from it.
            return unchecked(inode ^ (device * DeviceMixMultiplier));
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
