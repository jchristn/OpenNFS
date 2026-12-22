namespace Test.Shared.Compliance
{
    using System;
    using System.IO;

    /// <summary>
    /// Platform conditions for NFSv3-family cases that depend on Unix permission bits of the test process.
    /// </summary>
    internal static class V3Platform
    {
        /// <summary>
        /// Gets a skip reason for cases that need a mode 0000 file to be unreadable by the test process: null on Unix when
        /// the process is not root, otherwise the reason.
        /// </summary>
        internal static string? PermissionSkipReason
        {
            get
            {
                if (OperatingSystem.IsWindows())
                {
                    return "Unix permission bits are needed to make a file unreadable to the server process; this host is Windows.";
                }

                if (Environment.UserName == "root")
                {
                    return "The test process runs as root, which can read a mode 0000 file, so NFS3ERR_ACCES cannot be produced this way.";
                }

                return null;
            }
        }

        /// <summary>
        /// Sets Unix permission bits on a path; does nothing on Windows.
        /// </summary>
        /// <param name="path">Path.</param>
        /// <param name="mode">Mode bits.</param>
        internal static void SetMode(string path, UnixFileMode mode)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        }
    }
}
