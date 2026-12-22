namespace OpenNFS.Server.Internal.V42
{
    using System;
    using OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// A COMPOUND request decoded one operation at a time (RFC 8881 Section 16.2.3, RFC 7862 Section 15): the operations that decoded, and the
    /// result for the first one that did not, which the executor appends once every earlier operation has succeeded.
    /// </summary>
    internal sealed class Nfs42DecodedCompound
    {
        internal Nfs42DecodedCompound(COMPOUND4args arguments, uint declaredOperationCount, nfs_resop4? decodeFailure, nfsstat4 decodeFailureStatus)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            Arguments = arguments;
            DeclaredOperationCount = declaredOperationCount;
            DecodeFailure = decodeFailure;
            DecodeFailureStatus = decodeFailureStatus;
        }

        /// <summary>
        /// Gets the tag, minor version, and the operations that decoded, in request order.
        /// </summary>
        internal COMPOUND4args Arguments { get; }

        /// <summary>
        /// Gets the operation count the request declared, which SEQUENCE compares with the session's ca_maxoperations
        /// (RFC 8881 Section 18.46.3) whether or not that many operations are present.
        /// </summary>
        internal uint DeclaredOperationCount { get; }

        /// <summary>
        /// Gets the result for the operation that could not be decoded or executed (NFS4ERR_BADXDR, NFS4ERR_OP_ILLEGAL,
        /// NFS4ERR_BADHANDLE, or NFS4ERR_RESOURCE), or null when every declared operation decoded.
        /// </summary>
        internal nfs_resop4? DecodeFailure { get; }

        /// <summary>
        /// Gets the status carried by <see cref="DecodeFailure"/>; <see cref="nfsstat4.NFS4_OK"/> when there is none.
        /// </summary>
        internal nfsstat4 DecodeFailureStatus { get; }
    }
}
