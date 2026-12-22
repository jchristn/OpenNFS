namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// One operation of a COMPOUND as decoded: its arguments, or the status its decoding failed with.
    /// </summary>
    internal sealed class Nfs41DecodedOperation
    {
        internal Nfs41DecodedOperation(nfs_opnum4 operation, nfs_argop4? arguments, nfsstat4 decodeStatus)
            : this(operation, arguments, decodeStatus, null)
        {
        }

        internal Nfs41DecodedOperation(nfs_opnum4 operation, nfs_argop4? arguments, nfsstat4 decodeStatus, object? extensionArguments)
        {
            Operation = operation;
            Arguments = arguments;
            DecodeStatus = decodeStatus;
            ExtensionArguments = extensionArguments;
        }

        /// <summary>The operation number, or OP_ILLEGAL for an operation number this minor version does not define.</summary>
        internal nfs_opnum4 Operation { get; }

        internal nfs_argop4? Arguments { get; }

        /// <summary>
        /// The arguments of an operation a later minor version adds (INfs41MinorVersionExtension), or null.
        /// </summary>
        internal object? ExtensionArguments { get; }

        /// <summary>NFS4_OK, NFS4ERR_OP_ILLEGAL or NFS4ERR_BADXDR.</summary>
        internal nfsstat4 DecodeStatus { get; }
    }
}
