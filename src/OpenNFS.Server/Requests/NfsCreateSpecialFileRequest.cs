namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;

    /// <summary>
    /// Request context for creating a special file (a named pipe, a socket or a device) beneath a host-local directory path.
    /// </summary>
    public sealed class NfsCreateSpecialFileRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsCreateSpecialFileRequest"/> class.
        /// </summary>
        /// <param name="parentDirectorySourcePath">Host-local source path for the parent directory.</param>
        /// <param name="entryName">Single entry name to create beneath the parent directory.</param>
        /// <param name="specialFileKind">Kind of special file to create.</param>
        /// <param name="deviceMajor">
        /// Major device number for a character or block device (NFSv4 <c>specdata1</c>); ignored for other kinds.
        /// Default value: <c>0</c>.
        /// </param>
        /// <param name="deviceMinor">
        /// Minor device number for a character or block device (NFSv4 <c>specdata2</c>); ignored for other kinds.
        /// Default value: <c>0</c>.
        /// </param>
        /// <param name="cancellationToken">Cancellation token for the create operation.</param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="parentDirectorySourcePath"/> or <paramref name="entryName"/> is empty or whitespace.
        /// </exception>
        public NfsCreateSpecialFileRequest(
            string parentDirectorySourcePath,
            string entryName,
            NfsSpecialFileKind specialFileKind,
            uint deviceMajor = 0,
            uint deviceMinor = 0,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(parentDirectorySourcePath))
            {
                throw new ArgumentException("The create-special-file request must contain a non-empty parent directory source path.", nameof(parentDirectorySourcePath));
            }

            if (string.IsNullOrWhiteSpace(entryName))
            {
                throw new ArgumentException("The create-special-file request must contain a non-empty entry name.", nameof(entryName));
            }

            ParentDirectorySourcePath = parentDirectorySourcePath;
            EntryName = entryName;
            SpecialFileKind = specialFileKind;
            DeviceMajor = deviceMajor;
            DeviceMinor = deviceMinor;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the host-local source path for the parent directory.
        /// </summary>
        public string ParentDirectorySourcePath { get; }

        /// <summary>
        /// Gets the single entry name to create beneath the parent directory.
        /// </summary>
        public string EntryName { get; }

        /// <summary>
        /// Gets the kind of special file to create.
        /// </summary>
        public NfsSpecialFileKind SpecialFileKind { get; }

        /// <summary>
        /// Gets the major device number for a character or block device.
        /// </summary>
        public uint DeviceMajor { get; }

        /// <summary>
        /// Gets the minor device number for a character or block device.
        /// </summary>
        public uint DeviceMinor { get; }

        /// <summary>
        /// Gets the cancellation token for the create operation.
        /// </summary>
        public CancellationToken CancellationToken { get; }
    }
}
