namespace Test.Shared.Infrastructure
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Text;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Builds RPC call bytes by hand (so tests can break any field) and checks replies.
    /// </summary>
    internal static class HardeningRpcWire
    {
        internal const int AuthNone = 0;
        internal const int AuthSys = 1;
        internal const int AuthTls = 7;

        internal static byte[] Call(
            uint xid,
            uint program,
            uint version,
            uint procedure,
            uint rpcVersion = 2,
            int credentialFlavor = AuthNone,
            byte[]? credentialBody = null,
            int verifierFlavor = AuthNone,
            byte[]? verifierBody = null,
            byte[]? arguments = null,
            uint? credentialLengthOverride = null,
            uint? verifierLengthOverride = null)
        {
            using MemoryStream stream = new MemoryStream();
            WriteUInt32(stream, xid);
            WriteUInt32(stream, 0);
            WriteUInt32(stream, rpcVersion);
            WriteUInt32(stream, program);
            WriteUInt32(stream, version);
            WriteUInt32(stream, procedure);
            WriteOpaqueAuth(stream, credentialFlavor, credentialBody ?? Array.Empty<byte>(), credentialLengthOverride);
            WriteOpaqueAuth(stream, verifierFlavor, verifierBody ?? Array.Empty<byte>(), verifierLengthOverride);
            if (arguments is not null)
            {
                stream.Write(arguments);
            }

            return stream.ToArray();
        }

        internal static byte[] AuthSysBody(string machineName, uint uid, uint gid, uint[] gids)
        {
            using MemoryStream stream = new MemoryStream();
            WriteUInt32(stream, 0);
            byte[] name = Encoding.ASCII.GetBytes(machineName);
            WriteOpaque(stream, name);
            WriteUInt32(stream, uid);
            WriteUInt32(stream, gid);
            WriteUInt32(stream, (uint)gids.Length);
            for (int index = 0; index < gids.Length; index++)
            {
                WriteUInt32(stream, gids[index]);
            }

            return stream.ToArray();
        }

        internal static void WriteUInt32(Stream stream, uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }

        internal static void WriteOpaque(Stream stream, byte[] value)
        {
            WriteUInt32(stream, (uint)value.Length);
            stream.Write(value);
            int padding = (4 - (value.Length % 4)) % 4;
            for (int index = 0; index < padding; index++)
            {
                stream.WriteByte(0);
            }
        }

        internal static void RequireAccepted(RpcMessageEnvelope? reply, uint xid, accept_stat expected, string context)
        {
            accepted_reply accepted = RequireBody(reply, xid, context).areply
                ?? throw new InvalidOperationException(context + ": expected MSG_ACCEPTED " + expected + " but the call was denied (" + Describe(reply) + ").");
            if (accepted.reply_data?.stat != expected)
            {
                throw new InvalidOperationException(context + ": expected accept_stat " + expected + " but got " + Describe(reply) + ".");
            }
        }

        internal static void RequireDenied(RpcMessageEnvelope? reply, uint xid, reject_stat expected, auth_stat? authStatus, string context)
        {
            rejected_reply rejected = RequireBody(reply, xid, context).rreply
                ?? throw new InvalidOperationException(context + ": expected MSG_DENIED " + expected + " but got " + Describe(reply) + ".");
            if (rejected.stat != expected || (authStatus.HasValue && rejected.stat_value != authStatus.Value))
            {
                throw new InvalidOperationException(
                    context + ": expected MSG_DENIED " + expected + (authStatus.HasValue ? " / " + authStatus.Value : string.Empty)
                    + " but got " + Describe(reply) + ".");
            }
        }

        internal static string Describe(RpcMessageEnvelope? reply)
        {
            if (reply is null)
            {
                return "no reply";
            }

            reply_body? body = reply.Header.body?.rbody;
            if (body is null)
            {
                return "a non-reply message";
            }

            if (body.areply is not null)
            {
                string text = "MSG_ACCEPTED " + body.areply.reply_data?.stat;
                accepted_reply_reply_data_mismatch_info? mismatch = body.areply.reply_data?.mismatch_info;
                return mismatch is null ? text : text + " (" + mismatch.low + ".." + mismatch.high + ")";
            }

            if (body.rreply is not null)
            {
                string text = "MSG_DENIED " + body.rreply.stat;
                if (body.rreply.stat_value.HasValue)
                {
                    text += " / " + body.rreply.stat_value.Value;
                }

                if (body.rreply.mismatch_info is not null)
                {
                    text += " (" + body.rreply.mismatch_info.low + ".." + body.rreply.mismatch_info.high + ")";
                }

                return text;
            }

            return "an empty reply body";
        }

        private static reply_body RequireBody(RpcMessageEnvelope? reply, uint xid, string context)
        {
            if (reply is null)
            {
                throw new InvalidOperationException(context + ": no reply arrived.");
            }

            if (reply.Header.xid != xid)
            {
                throw new InvalidOperationException(context + ": the reply carried xid " + reply.Header.xid + ", expected " + xid + ".");
            }

            return reply.Header.body?.rbody ?? throw new InvalidOperationException(context + ": the message is not a reply.");
        }

        private static void WriteOpaqueAuth(Stream stream, int flavor, byte[] body, uint? lengthOverride)
        {
            WriteUInt32(stream, unchecked((uint)flavor));
            if (lengthOverride.HasValue)
            {
                WriteUInt32(stream, lengthOverride.Value);
                stream.Write(body);
                return;
            }

            WriteOpaque(stream, body);
        }
    }
}
