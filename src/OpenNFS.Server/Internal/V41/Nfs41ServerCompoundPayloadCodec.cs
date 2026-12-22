namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Security.Cryptography;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    internal static class Nfs41ServerCompoundPayloadCodec
    {
        internal static RpcMessageEnvelope CreateAcceptedSuccessReply(uint xid, COMPOUND4res value)
        {
            ArgumentNullException.ThrowIfNull(value);

            XdrWriter writer = new XdrWriter();
            value.WriteTo(writer);

            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.SUCCESS,
                procedurePayload: writer.ToArray());
        }

        internal static byte[] EncodeCompoundResult(COMPOUND4res value)
        {
            ArgumentNullException.ThrowIfNull(value);

            XdrWriter writer = new XdrWriter();
            value.WriteTo(writer);
            return writer.ToArray();
        }

        internal static T ReadPayload<T>(ReadOnlyMemory<byte> payload, Func<XdrReader, T> readValue)
        {
            ArgumentNullException.ThrowIfNull(readValue);

            XdrReader reader = new XdrReader(payload);
            T value = readValue(reader);
            reader.EnsureFullyConsumed();
            return value;
        }
    }
}
