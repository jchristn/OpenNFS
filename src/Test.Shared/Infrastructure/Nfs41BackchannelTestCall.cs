namespace Test.Shared.Infrastructure
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// One callback operation an <see cref="Nfs41BackchannelTestClient"/> received.
    /// </summary>
    internal sealed class Nfs41BackchannelTestCall
    {
        internal Nfs41BackchannelTestCall(nfs_cb_opnum4 operation, string fileHandle, stateid4? stateId, uint value, uint minorVersion, uint[]? mask)
        {
            Operation = operation;
            FileHandle = fileHandle;
            StateId = stateId;
            Value = value;
            MinorVersion = minorVersion;
            Mask = mask;
        }

        internal nfs_cb_opnum4 Operation { get; }

        /// <summary>Gets the filehandle in hexadecimal, or empty.</summary>
        internal string FileHandle { get; }

        internal stateid4? StateId { get; }

        /// <summary>Gets the CB_SEQUENCE sequenceid, or the CB_RECALL_ANY objects to keep.</summary>
        internal uint Value { get; }

        internal uint MinorVersion { get; }

        /// <summary>Gets the CB_GETATTR attribute request or the CB_RECALL_ANY type mask.</summary>
        internal uint[]? Mask { get; }
    }
}
