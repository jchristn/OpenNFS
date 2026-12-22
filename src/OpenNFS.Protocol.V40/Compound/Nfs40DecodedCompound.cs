namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// A COMPOUND request decoded one operation at a time (RFC 7530 Section 15.2.4): the operations that decoded, and the
    /// result for the first one that did not, which the executor appends once every earlier operation has succeeded.
    /// </summary>
    internal sealed class Nfs40DecodedCompound
    {
        internal Nfs40DecodedCompound(COMPOUND4args arguments, nfs_resop4? decodeFailure, nfsstat4 decodeFailureStatus)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            Arguments = arguments;
            DecodeFailure = decodeFailure;
            DecodeFailureStatus = decodeFailureStatus;
        }

        /// <summary>
        /// Gets the tag, minor version, and the operations that decoded, in request order.
        /// </summary>
        internal COMPOUND4args Arguments { get; }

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
