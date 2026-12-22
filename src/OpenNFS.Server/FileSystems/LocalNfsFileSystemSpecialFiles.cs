namespace OpenNFS.Server.FileSystems
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;

    /// <summary>
    /// Creates and recognizes named pipes, sockets and devices through the host operating system, which .NET does not
    /// expose (it reports a named pipe or a socket as a regular file).
    /// </summary>
    internal static class LocalNfsFileSystemSpecialFiles
    {
        private const uint FileTypeMask = 0xF000U;
        private const uint FifoType = 0x1000U;
        private const uint CharacterDeviceType = 0x2000U;
        private const uint BlockDeviceType = 0x6000U;
        private const uint SocketType = 0xC000U;
        private const uint DefaultMode = 0x1B6U;
        private const int ErrorNotPermitted = 1;
        private const int ErrorAccessDenied = 13;
        private const int ErrorExists = 17;
        private const int UnixAddressFamily = 1;
        private const int StreamSocketType = 1;
        private const int MacOsSocketPathLength = 104;
        private const int LinuxSocketPathLength = 108;

        /// <summary>
        /// Maps the file-type bits of a POSIX <c>st_mode</c> to a special-file kind, or <c>null</c> for a regular file,
        /// a directory, a symbolic link or an unknown type.
        /// </summary>
        internal static NfsSpecialFileKind? FromFileMode(uint fileMode)
        {
            return (fileMode & FileTypeMask) switch
            {
                FifoType => NfsSpecialFileKind.Fifo,
                SocketType => NfsSpecialFileKind.Socket,
                CharacterDeviceType => NfsSpecialFileKind.CharacterDevice,
                BlockDeviceType => NfsSpecialFileKind.BlockDevice,
                _ => null,
            };
        }

        /// <summary>
        /// Creates a special file at the path.
        /// </summary>
        /// <exception cref="NotSupportedException">The host cannot create this kind, for example a device without privilege.</exception>
        /// <exception cref="UnauthorizedAccessException">The host denied writing the directory.</exception>
        /// <exception cref="IOException">The entry exists or the host call failed.</exception>
        internal static void Create(string parentDirectoryPath, string entryName, NfsSpecialFileKind kind, uint deviceMajor, uint deviceMinor)
        {
            ArgumentException.ThrowIfNullOrEmpty(parentDirectoryPath);
            ArgumentException.ThrowIfNullOrEmpty(entryName);
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            {
                throw new NotSupportedException("Special files can be created on Linux and macOS hosts only.");
            }

            string path = Path.Combine(parentDirectoryPath, entryName);
            try
            {
                switch (kind)
                {
                    case NfsSpecialFileKind.Fifo:
                        ThrowOnError(OperatingSystem.IsMacOS() ? mkfifo_macos(path, (ushort)DefaultMode) : mkfifo_linux(path, DefaultMode), path, kind);
                        return;

                    case NfsSpecialFileKind.Socket:
                        CreateSocket(parentDirectoryPath, path);
                        return;

                    case NfsSpecialFileKind.CharacterDevice:
                    case NfsSpecialFileKind.BlockDevice:
                        uint typeBits = kind == NfsSpecialFileKind.CharacterDevice ? CharacterDeviceType : BlockDeviceType;
                        int result = OperatingSystem.IsMacOS()
                            ? mknod_macos(path, (ushort)(typeBits | DefaultMode), (int)((deviceMajor << 24) | (deviceMinor & 0xFFFFFFU)))
                            : mknod_linux(path, typeBits | DefaultMode, CreateLinuxDevice(deviceMajor, deviceMinor));
                        ThrowOnError(result, path, kind);
                        return;

                    default:
                        throw new NotSupportedException("Unknown special file kind '" + kind.ToString() + "'.");
                }
            }
            catch (EntryPointNotFoundException exception)
            {
                throw new NotSupportedException("The host C library cannot create special files.", exception);
            }
            catch (DllNotFoundException exception)
            {
                throw new NotSupportedException("The host C library cannot create special files.", exception);
            }
        }

        private static void CreateSocket(string parentDirectoryPath, string path)
        {
            int maximumPathLength = OperatingSystem.IsMacOS() ? MacOsSocketPathLength : LinuxSocketPathLength;
            if (Encoding.UTF8.GetByteCount(path) < maximumPathLength)
            {
                BindSocket(path, path, maximumPathLength);
                return;
            }

            // sun_path holds about 100 bytes, less than many export paths. Bind a short temporary name through a short
            // symbolic link to the directory, then rename it in the directory to the requested name.
            string token = Guid.NewGuid().ToString("N").Substring(0, 12);
            string shortcut = Path.Combine(Path.GetTempPath().Length < 48 ? Path.GetTempPath() : "/tmp", "onfs-" + token);
            string temporaryName = ".onfs-socket-" + token;
            Directory.CreateSymbolicLink(shortcut, parentDirectoryPath);
            try
            {
                BindSocket(Path.Combine(shortcut, temporaryName), path, maximumPathLength);
            }
            finally
            {
                File.Delete(shortcut);
            }

            File.Move(Path.Combine(parentDirectoryPath, temporaryName), path, overwrite: false);
        }

        private static void BindSocket(string bindPath, string path, int maximumPathLength)
        {
            // A socket file is made by binding a Unix domain socket to its name; closing the socket leaves the file.
            int socketDescriptor = socket(UnixAddressFamily, StreamSocketType, 0);
            if (socketDescriptor < 0)
            {
                ThrowOnError(-1, path, NfsSpecialFileKind.Socket);
            }

            try
            {
                byte[] address = CreateSocketAddress(bindPath, maximumPathLength);
                ThrowOnError(bind(socketDescriptor, address, address.Length), path, NfsSpecialFileKind.Socket);
            }
            finally
            {
                close(socketDescriptor);
            }
        }

        private static byte[] CreateSocketAddress(string path, int maximumPathLength)
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(path);
            byte[] address = new byte[2 + maximumPathLength];
            if (OperatingSystem.IsMacOS())
            {
                // struct sockaddr_un: sun_len uint8, sun_family uint8, sun_path char[104].
                address[0] = (byte)address.Length;
                address[1] = UnixAddressFamily;
            }
            else
            {
                // struct sockaddr_un: sun_family uint16, sun_path char[108].
                address[0] = UnixAddressFamily;
            }

            Buffer.BlockCopy(pathBytes, 0, address, 2, pathBytes.Length);
            return address;
        }

        private static ulong CreateLinuxDevice(uint major, uint minor)
        {
            // glibc gnu_dev_makedev.
            ulong majorValue = major;
            ulong minorValue = minor;
            return ((majorValue & 0xFFFFF000UL) << 32)
                | ((majorValue & 0xFFFUL) << 8)
                | ((minorValue & 0xFFFFFF00UL) << 12)
                | (minorValue & 0xFFUL);
        }

        private static void ThrowOnError(int result, string path, NfsSpecialFileKind kind)
        {
            if (result == 0)
            {
                return;
            }

            int errno = Marshal.GetLastWin32Error();
            if (errno == ErrorNotPermitted && (kind == NfsSpecialFileKind.CharacterDevice || kind == NfsSpecialFileKind.BlockDevice))
            {
                throw new NotSupportedException("Creating a device needs a privilege the server process does not have.");
            }

            switch (errno)
            {
                case ErrorNotPermitted:
                case ErrorAccessDenied:
                    throw new UnauthorizedAccessException("The host denied creating '" + path + "'.");
                case ErrorExists:
                    throw new IOException("The entry '" + path + "' already exists.", errno);
                default:
                    throw new IOException("Creating the special file failed with errno " + errno.ToString(CultureInfo.InvariantCulture) + ".", errno);
            }
        }

        [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int mkfifo_macos(string path, ushort mode);

        [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int mkfifo_linux(string path, uint mode);

        [DllImport("libc", EntryPoint = "mknod", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int mknod_macos(string path, ushort mode, int device);

        [DllImport("libc", EntryPoint = "mknod", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int mknod_linux(string path, uint mode, ulong device);

        [DllImport("libc", EntryPoint = "socket", SetLastError = true)]
        private static extern int socket(int domain, int type, int protocol);

        [DllImport("libc", EntryPoint = "bind", SetLastError = true)]
        private static extern int bind(int socketDescriptor, byte[] address, int addressLength);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        private static extern int close(int descriptor);
    }
}
