namespace OpenNFS.Client.Sessions
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes CB_COMPOUND arguments one operation at a time (RFC 8881 Section 16.2.3, applied to the callback program by
    /// Section 20). The generated decoder rejects the whole request when an operation number has no union arm, but RFC 8881
    /// Section 20.13 and Section 15.2 require such an operation to get a CB_ILLEGAL result with NFS4ERR_OP_ILLEGAL after the
    /// results of the operations before it. An undefined operation number therefore ends decoding: it is replaced by
    /// OP_CB_ILLEGAL and whatever follows it is not read, because its arguments cannot be parsed.
    /// </summary>
    internal static class Nfs41CallbackCompoundDecoder
    {
        private const uint FirstDefinedOperation = (uint)nfs_cb_opnum4.OP_CB_GETATTR;
        private const uint LastDefinedOperation = (uint)nfs_cb_opnum4.OP_CB_NOTIFY_DEVICEID;

        /// <summary>
        /// Decodes <paramref name="payload"/> as CB_COMPOUND4args.
        /// </summary>
        /// <param name="payload">The procedure arguments.</param>
        /// <returns>The arguments; an undefined operation number is the last entry, as OP_CB_ILLEGAL.</returns>
        /// <exception cref="XdrDataException">The header or a defined operation does not decode, or bytes follow the last
        /// declared operation.</exception>
        internal static CB_COMPOUND4args Decode(ReadOnlyMemory<byte> payload)
        {
            XdrReader reader = new XdrReader(payload);
            CB_COMPOUND4args arguments = new CB_COMPOUND4args();
            arguments.tag = utf8str_cs.ReadFrom(reader);
            arguments.minorversion = reader.ReadUInt32();
            arguments.callback_ident = reader.ReadUInt32();
            uint count = reader.ReadUInt32();

            // Nothing is allocated from the wire count: each operation needs at least its four-byte number.
            List<nfs_cb_argop4> operations = new List<nfs_cb_argop4>();
            for (uint index = 0; index < count; index++)
            {
                if (reader.RemainingLength < 4)
                {
                    throw new XdrDataException("CB_COMPOUND declares " + count + " operations but holds " + index + ".", reader.Position);
                }

                uint operation = BinaryPrimitives.ReadUInt32BigEndian(payload.Span.Slice(reader.Position, 4));
                if (operation == (uint)nfs_cb_opnum4.OP_CB_ILLEGAL || operation < FirstDefinedOperation || operation > LastDefinedOperation)
                {
                    // RFC 8881 Section 20.13: an undefined operation (or CB_ILLEGAL itself) gets the CB_ILLEGAL result
                    // and ends the request.
                    operations.Add(new nfs_cb_argop4 { argop = (uint)nfs_cb_opnum4.OP_CB_ILLEGAL });
                    arguments.argarray = operations.ToArray();
                    return arguments;
                }

                operations.Add(nfs_cb_argop4.ReadFrom(reader));
            }

            reader.EnsureFullyConsumed();
            arguments.argarray = operations.ToArray();
            return arguments;
        }
    }
}
