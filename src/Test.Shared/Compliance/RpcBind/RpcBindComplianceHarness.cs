namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Threading;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Drives <see cref="RpcBindService"/> the way a port 111 listener would: each call and reply goes through the RPC
    /// message codec, so the procedure arguments and results are checked as wire bytes (RFC 1833).
    /// </summary>
    internal static class RpcBindComplianceHarness
    {
        internal const uint Program = 100000;
        internal const uint Tcp = 6;
        internal const uint Udp = 17;

        private static int _NextXid = 0x52420000;

        internal static RpcConnectionInfo LocalTcp { get; } = new RpcConnectionInfo(RpcTransportProtocol.Tcp, new IPEndPoint(IPAddress.Loopback, 900), new IPEndPoint(IPAddress.Loopback, 111));

        internal static RpcConnectionInfo LocalUdp { get; } = new RpcConnectionInfo(RpcTransportProtocol.Udp, new IPEndPoint(IPAddress.Loopback, 901), new IPEndPoint(IPAddress.Loopback, 111));

        internal static RpcConnectionInfo RemoteTcp { get; } = new RpcConnectionInfo(RpcTransportProtocol.Tcp, new IPEndPoint(IPAddress.Parse("192.0.2.7"), 902), new IPEndPoint(IPAddress.Loopback, 111));

        internal static RpcMessageEnvelope Call(RpcBindService service, uint version, uint procedure, byte[] arguments, RpcConnectionInfo? connection = null)
        {
            uint xid = unchecked((uint)Interlocked.Increment(ref _NextXid));
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(xid, Program, version, procedure, procedurePayload: arguments);
            RpcMessageEnvelope decodedCall = RpcMessageCodec.Decode(RpcMessageCodec.Encode(call));
            RpcMessageEnvelope received = new RpcMessageEnvelope(decodedCall.Header, decodedCall.ProcedurePayload, null, connection ?? LocalTcp);
            RpcMessageEnvelope reply = RpcMessageCodec.Decode(RpcMessageCodec.Encode(service.Dispatch(received)));
            Require(reply.Header.xid == xid, "the reply xid " + reply.Header.xid + " is not the call's " + xid);
            Require(reply.Header.body?.mtype == msg_type.REPLY, "the answer is not a REPLY");
            return reply;
        }

        internal static T Result<T>(RpcMessageEnvelope reply, Func<XdrReader, T> read, string subject)
        {
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            Require(verifier?.flavor == auth_flavor.AUTH_NONE && (verifier.body?.Length ?? 0) == 0, subject + ": the reply verifier is not an empty AUTH_NONE verifier");
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            T value = read(reader);
            reader.EnsureFullyConsumed();
            return value;
        }

        internal static void Void(RpcMessageEnvelope reply, string subject)
        {
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
            Require(reply.ProcedurePayload.Length == 0, subject + ": the void result carries " + reply.ProcedurePayload.Length + " bytes");
        }

        internal static bool Boolean(RpcMessageEnvelope reply, string subject)
        {
            return Result(reply, static reader => reader.ReadBoolean(), subject);
        }

        internal static uint UInt32(RpcMessageEnvelope reply, string subject)
        {
            return Result(reply, static reader => reader.ReadUInt32(), subject);
        }

        internal static string String(RpcMessageEnvelope reply, string subject)
        {
            return Result(reply, static reader => reader.ReadString(), subject);
        }

        internal static byte[] Encode<T>(T value, Action<XdrWriter, T> write)
        {
            XdrWriter writer = new XdrWriter();
            write(writer, value);
            return writer.ToArray();
        }

        internal static byte[] EncodeMapping(uint program, uint version, uint protocol, uint port)
        {
            return Encode(new mapping { prog = program, vers = version, prot = protocol, port = port }, static (writer, value) => value.WriteTo(writer));
        }

        internal static byte[] EncodeRpcb(uint program, uint version, string netId, string address, string owner)
        {
            return Encode(new rpcb { r_prog = program, r_vers = version, r_netid = netId, r_addr = address, r_owner = owner }, static (writer, value) => value.WriteTo(writer));
        }

        internal static byte[] EncodeString(string value)
        {
            return Encode(value, static (writer, payload) => writer.WriteString(payload));
        }

        /// <summary>
        /// Reads a port mapper <c>pmaplist</c> (RFC 1833 Section 3.1): <c>struct *pmaplist</c> is an optional-data chain,
        /// a TRUE before each mapping and a FALSE after the last.
        /// </summary>
        internal static IReadOnlyList<mapping> ReadPortmapList(XdrReader reader)
        {
            List<mapping> mappings = new List<mapping>();
            while (reader.ReadBoolean())
            {
                mappings.Add(mapping.ReadFrom(reader));
            }

            return mappings;
        }

        internal static void WritePortmapList(XdrWriter writer, IReadOnlyList<mapping> mappings)
        {
            foreach (mapping item in mappings)
            {
                writer.WriteBoolean(true);
                item.WriteTo(writer);
            }

            writer.WriteBoolean(false);
        }

        internal static IReadOnlyList<rpcb> ReadRpcbList(XdrReader reader)
        {
            List<rpcb> entries = new List<rpcb>();
            for (rp__list? item = rpcblist_ptr.ReadFrom(reader).Value; item is not null; item = item.rpcb_next)
            {
                entries.Add(item.rpcb_map!);
            }

            return entries;
        }

        internal static IReadOnlyList<rpcb_entry> ReadEntryList(XdrReader reader)
        {
            List<rpcb_entry> entries = new List<rpcb_entry>();
            for (rpcb_entry_list? item = rpcb_entry_list_ptr.ReadFrom(reader).Value; item is not null; item = item.rpcb_entry_next)
            {
                entries.Add(item.rpcb_entry_map!);
            }

            return entries;
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message + ".");
            }
        }
    }
}
