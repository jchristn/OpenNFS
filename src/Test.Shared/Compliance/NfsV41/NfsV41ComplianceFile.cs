namespace Test.Shared.Compliance
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// A file opened through the NFSv4.1 compliance harness: its filehandle and the open stateid.
    /// </summary>
    internal sealed class NfsV41ComplianceFile
    {
        /// <summary>
        /// Initializes the value.
        /// </summary>
        /// <param name="handle">Filehandle.</param>
        /// <param name="openStateId">Open stateid returned by OPEN.</param>
        internal NfsV41ComplianceFile(byte[] handle, stateid4 openStateId)
        {
            Handle = handle;
            OpenStateId = openStateId;
        }

        /// <summary>Gets the filehandle.</summary>
        internal byte[] Handle { get; }

        /// <summary>Gets the open stateid.</summary>
        internal stateid4 OpenStateId { get; }
    }
}
