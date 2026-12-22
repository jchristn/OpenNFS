namespace Test.Shared.Compliance
{
    /// <summary>
    /// Filehandles and the client ID an <see cref="Nfs42ComplianceProbe"/> builds its operations from.
    /// </summary>
    internal sealed class Nfs42ComplianceProbeContext
    {
        /// <summary>Initializes the context.</summary>
        /// <param name="rootHandle">The export root (a directory holding the probe files).</param>
        /// <param name="fileHandle">The regular file <c>file</c> (content <c>compliance</c>).</param>
        /// <param name="directoryHandle">The directory <c>dir</c>.</param>
        /// <param name="clientId">The client ID of the session.</param>
        internal Nfs42ComplianceProbeContext(byte[] rootHandle, byte[] fileHandle, byte[] directoryHandle, ulong clientId)
        {
            RootHandle = rootHandle;
            FileHandle = fileHandle;
            DirectoryHandle = directoryHandle;
            ClientId = clientId;
        }

        /// <summary>Gets the export root handle.</summary>
        internal byte[] RootHandle { get; }

        /// <summary>Gets the handle of the regular file <c>file</c>.</summary>
        internal byte[] FileHandle { get; }

        /// <summary>Gets the handle of the directory <c>dir</c>.</summary>
        internal byte[] DirectoryHandle { get; }

        /// <summary>Gets the client ID.</summary>
        internal ulong ClientId { get; }
    }
}
