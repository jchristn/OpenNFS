namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// A COMPOUND4args decoded one operation at a time: the operations that decoded, and the operation number and status
    /// (NFS4ERR_OP_ILLEGAL or NFS4ERR_BADXDR) of the operation at which decoding stopped, if any.
    /// </summary>
    internal sealed class Nfs40DecodedCompound
    {
        internal Nfs40DecodedCompound(COMPOUND4args arguments, nfs_opnum4? failedOperation, nfsstat4 failureStatus)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            Arguments = arguments;
            FailedOperation = failedOperation;
            FailureStatus = failureStatus;
        }

        /// <summary>Gets the header and the decoded operations.</summary>
        internal COMPOUND4args Arguments { get; }

        /// <summary>Gets the operation at which decoding stopped (OP_ILLEGAL for an undefined number), or null.</summary>
        internal nfs_opnum4? FailedOperation { get; }

        /// <summary>Gets the status for <see cref="FailedOperation"/>; NFS4_OK when decoding did not stop.</summary>
        internal nfsstat4 FailureStatus { get; }
    }
}
