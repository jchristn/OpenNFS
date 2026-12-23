namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// One operation's result as it goes on the wire: the encoded nfs_resop4 and its status.
    /// </summary>
    internal sealed class Nfs41OperationOutcome
    {
        internal Nfs41OperationOutcome(byte[] encoded, nfsstat4 status)
        {
            ArgumentNullException.ThrowIfNull(encoded);
            Encoded = encoded;
            Status = status;
        }

        internal byte[] Encoded { get; }

        internal nfsstat4 Status { get; }

        internal static Nfs41OperationOutcome From(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return new Nfs41OperationOutcome(Nfs41ReplyBuilder.Encode(result), Nfs41ResultFactory.GetStatus(result));
        }

        /// <summary>
        /// The result of an operation that failed with a status that carries no result body. For an NFSv4.1 operation this
        /// is the NFSv4.1 encoding; for an operation a later minor version adds, every such error result is the operation
        /// number followed by the status (RFC 7862 Section 15, the default arm of each result union).
        /// </summary>
        internal static Nfs41OperationOutcome ForStatus(uint operationNumber, nfsstat4 status)
        {
            if (operationNumber == (uint)nfs_opnum4.OP_ILLEGAL)
            {
                // A request that ended before the operation number is reported on OP_ILLEGAL with NFS4ERR_BADXDR.
                return From(new nfs_resop4 { resop = nfs_opnum4.OP_ILLEGAL, opillegal = new ILLEGAL4res { status = status } });
            }

            if (Nfs41CompoundDecoder.IsDefinedOperation(operationNumber))
            {
                return From(Nfs41ResultFactory.CreateStatus((nfs_opnum4)operationNumber, status));
            }

            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(operationNumber);
            writer.WriteInt32((int)status);
            return new Nfs41OperationOutcome(writer.ToArray(), status);
        }
    }
}
