namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.InteropServices;
    using Microsoft.Win32.SafeHandles;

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
        private const int MacOsChangeTimeOffset = 64;
        private const int LinuxChangeTimeOffset = 104;
        private const int LinuxCurrentDirectory = -100;
        private const int MacOsCurrentDirectory = -2;
        private const uint WindowsFileReadAttributes = 0x80;
        private const uint WindowsShareAll = 0x7;
        private const uint WindowsOpenExisting = 3;
        private const uint WindowsBackupSemantics = 0x02000000;
        private const uint WindowsOpenReparsePoint = 0x00200000;
        private const int WindowsFileInformationSize = 52;
        private const int WindowsCreationTimeOffset = 4;
        private const int WindowsLastWriteTimeOffset = 20;
        private const int WindowsVolumeSerialOffset = 28;
        private const int WindowsLinkCountOffset = 40;
        private const int WindowsFileIndexHighOffset = 44;
        private const int WindowsFileIndexLowOffset = 48;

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

            // linkat without AT_SYMLINK_FOLLOW links a symbolic link itself; plain link() follows it on macOS.
            int currentDirectory = OperatingSystem.IsMacOS() ? MacOsCurrentDirectory : LinuxCurrentDirectory;
            if (linkat(currentDirectory, existingPath, currentDirectory, linkPath, 0) == 0)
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
        /// under one export do not share a number. On Windows it is the file index mixed with the volume serial number, from
        /// GetFileInformationByHandle, which hard links share and a rename keeps. Returns null on other hosts or when the
        /// call is unavailable.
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
            ArgumentException.ThrowIfNullOrEmpty(path);
            return TryStat(path, null, out linkCount, out fileId, out _, out _);
        }

        /// <summary>
        /// Reads the link count, the object's number, the status change time (st_ctime, which chmod, chown, link
        /// and writes all advance) and st_mode (file type and permission bits) with one lstat call. On Windows the change
        /// time is the later of the last write and creation times and the mode is 0 (Windows has no st_mode).
        /// </summary>
        internal static bool TryReadStat(string path, out uint linkCount, out ulong fileId, out DateTimeOffset changeTimeUtc, out uint fileMode)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            return TryStat(path, null, out linkCount, out fileId, out changeTimeUtc, out fileMode);
        }

        /// <summary>
        /// Tells whether lstat of the path fails with EACCES: a directory on the way may not be searched (mode 000),
        /// which .NET reports the same way as a missing file. False on Windows and when lstat is unavailable.
        /// </summary>
        internal static bool IsSearchDenied(string path)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            if (OperatingSystem.IsWindows())
            {
                return false;
            }

            byte[] buffer = new byte[StatBufferSize];
            try
            {
                bool inode64 = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
                int result = inode64 ? lstat_inode64(path, buffer) : lstat(path, buffer);
                return result != 0 && Marshal.GetLastWin32Error() == ErrorAccessDenied;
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

        /// <summary>
        /// Reads the link count and fileid of an open file with fstat, which works after the file's last name is gone.
        /// </summary>
        internal static bool TryReadStat(SafeFileHandle handle, out uint linkCount, out ulong fileId)
        {
            ArgumentNullException.ThrowIfNull(handle);
            return TryStat(null, handle, out linkCount, out fileId, out _, out _);
        }

        /// <summary>
        /// Flushes an open file's data and metadata to stable storage (fsync).
        /// </summary>
        internal static void FlushToDisk(SafeFileHandle handle)
        {
            ArgumentNullException.ThrowIfNull(handle);
            if (OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Flushing a retained file handle is supported on Linux and macOS.");
            }

            bool added = false;
            try
            {
                handle.DangerousAddRef(ref added);
                if (fsync(handle.DangerousGetHandle().ToInt32()) != 0)
                {
                    int errno = Marshal.GetLastWin32Error();
                    throw new IOException("Flushing the file failed with errno " + errno.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".", errno);
                }
            }
            finally
            {
                if (added)
                {
                    handle.DangerousRelease();
                }
            }
        }

        private static bool TryStat(string? path, SafeFileHandle? handle, out uint linkCount, out ulong fileId, out DateTimeOffset changeTimeUtc, out uint fileMode)
        {
            linkCount = 0;
            fileId = 0;
            changeTimeUtc = DateTimeOffset.UnixEpoch;
            fileMode = 0;
            if (OperatingSystem.IsWindows())
            {
                return TryStatWindows(path, handle, out linkCount, out fileId, out changeTimeUtc);
            }

            byte[] buffer = new byte[StatBufferSize];
            bool added = false;
            try
            {
                int descriptor = -1;
                if (handle is not null)
                {
                    handle.DangerousAddRef(ref added);
                    descriptor = handle.DangerousGetHandle().ToInt32();
                }

                if (OperatingSystem.IsMacOS())
                {
                    bool inode64 = RuntimeInformation.ProcessArchitecture == Architecture.X64;
                    int result = path is not null
                        ? (inode64 ? lstat_inode64(path, buffer) : lstat(path, buffer))
                        : (inode64 ? fstat_inode64(descriptor, buffer) : fstat(descriptor, buffer));
                    if (result != 0)
                    {
                        return false;
                    }

                    // struct stat (64-bit inode): st_dev int32, st_mode uint16, st_nlink uint16, st_ino uint64.
                    // st_uid, st_gid and st_rdev follow, then st_atimespec at 32, st_mtimespec at 48, st_ctimespec at 64.
                    fileMode = BitConverter.ToUInt16(buffer, 4);
                    linkCount = BitConverter.ToUInt16(buffer, 6);
                    fileId = MixFileId(BitConverter.ToUInt32(buffer, 0), BitConverter.ToUInt64(buffer, InodeOffset));
                    changeTimeUtc = ReadTimespec(buffer, MacOsChangeTimeOffset);
                    return true;
                }

                if (!OperatingSystem.IsLinux())
                {
                    return false;
                }

                int linuxResult = path is not null ? lstat(path, buffer) : fstat(descriptor, buffer);
                if (linuxResult != 0)
                {
                    return false;
                }

                // Both layouts start with a 64-bit st_dev and a 64-bit st_ino. x86_64 then has a 64-bit st_nlink; the
                // generic layout (arm64) has st_mode before a 32-bit st_nlink.
                if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                {
                    linkCount = (uint)Math.Min(BitConverter.ToUInt64(buffer, 16), uint.MaxValue);
                    fileMode = BitConverter.ToUInt32(buffer, 24);
                }
                else if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                {
                    fileMode = BitConverter.ToUInt32(buffer, 16);
                    linkCount = BitConverter.ToUInt32(buffer, 20);
                }
                else
                {
                    return false;
                }

                // st_ctim is at 104 in both layouts.
                fileId = MixFileId(BitConverter.ToUInt64(buffer, 0), BitConverter.ToUInt64(buffer, InodeOffset));
                changeTimeUtc = ReadTimespec(buffer, LinuxChangeTimeOffset);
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
            finally
            {
                if (added)
                {
                    handle!.DangerousRelease();
                }
            }
        }

        private static bool TryStatWindows(string? path, SafeFileHandle? handle, out uint linkCount, out ulong fileId, out DateTimeOffset changeTimeUtc)
        {
            linkCount = 0;
            fileId = 0;
            changeTimeUtc = DateTimeOffset.UnixEpoch;
            byte[] buffer = new byte[WindowsFileInformationSize];
            try
            {
                if (handle is not null)
                {
                    if (!GetFileInformationByHandle(handle, buffer))
                    {
                        return false;
                    }
                }
                else
                {
                    // FILE_READ_ATTRIBUTES does not conflict with any share mode, so this works while others hold the file
                    // open. Backup semantics opens a directory; open-reparse-point reads a symbolic link itself.
                    using SafeFileHandle opened = CreateFileW(
                        path!,
                        WindowsFileReadAttributes,
                        WindowsShareAll,
                        IntPtr.Zero,
                        WindowsOpenExisting,
                        WindowsBackupSemantics | WindowsOpenReparsePoint,
                        IntPtr.Zero);
                    if (opened.IsInvalid || !GetFileInformationByHandle(opened, buffer))
                    {
                        return false;
                    }
                }
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch (DllNotFoundException)
            {
                return false;
            }

            // BY_HANDLE_FILE_INFORMATION: dwFileAttributes, three FILETIMEs (creation at 4, last access at 12, last write
            // at 20), dwVolumeSerialNumber at 28, nFileSizeHigh, nFileSizeLow, nNumberOfLinks at 40, nFileIndexHigh at 44,
            // nFileIndexLow at 48.
            linkCount = BitConverter.ToUInt32(buffer, WindowsLinkCountOffset);
            ulong fileIndex = ((ulong)BitConverter.ToUInt32(buffer, WindowsFileIndexHighOffset) << 32) | BitConverter.ToUInt32(buffer, WindowsFileIndexLowOffset);
            fileId = MixFileId(BitConverter.ToUInt32(buffer, WindowsVolumeSerialOffset), fileIndex);
            DateTimeOffset creation = ReadFileTime(buffer, WindowsCreationTimeOffset);
            DateTimeOffset lastWrite = ReadFileTime(buffer, WindowsLastWriteTimeOffset);
            changeTimeUtc = lastWrite >= creation ? lastWrite : creation;
            return true;
        }

        private static DateTimeOffset ReadFileTime(byte[] buffer, int offset)
        {
            long fileTime = BitConverter.ToInt64(buffer, offset);
            if (fileTime <= 0L)
            {
                return DateTimeOffset.UnixEpoch;
            }

            DateTimeOffset value = DateTimeOffset.FromFileTime(fileTime).ToUniversalTime();
            return value < DateTimeOffset.UnixEpoch ? DateTimeOffset.UnixEpoch : value;
        }

        private static DateTimeOffset ReadTimespec(byte[] buffer, int offset)
        {
            long seconds = BitConverter.ToInt64(buffer, offset);
            long nanoseconds = BitConverter.ToInt64(buffer, offset + 8);
            if (seconds < 0L || nanoseconds < 0L || nanoseconds > 999_999_999L)
            {
                return DateTimeOffset.UnixEpoch;
            }

            return DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(nanoseconds / 100L);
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

        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
        private static extern int fstat(int descriptor, byte[] buffer);

        [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
        private static extern int fstat_inode64(int descriptor, byte[] buffer);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        private static extern int fsync(int descriptor);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int linkat(int existingDirectory, string existingPath, int linkDirectory, string linkPath, int flags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFileW(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, byte[] information);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);
    }
}
