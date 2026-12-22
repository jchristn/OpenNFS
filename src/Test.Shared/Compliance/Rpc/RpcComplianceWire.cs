namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Raw TCP helpers for the ONC RPC compliance cases: send arbitrary encoded records (including ones the codec refuses
    /// to build, such as RPC version 3 calls) and read the next reply, plus reply-shape assertions with RFC 5531 wording.
    /// </summary>
    internal sealed class RpcComplianceWire : IAsyncDisposable
    {
        private readonly TcpClient _Client;
        private readonly NetworkStream _Stream;
        private readonly RpcTcpTransport _Transport;

        private RpcComplianceWire(TcpClient client)
        {
            _Client = client;
            _Stream = client.GetStream();
            _Transport = new RpcTcpTransport(
                _Stream,
                new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20))));
        }

        internal static async Task<RpcComplianceWire> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            return new RpcComplianceWire(client);
        }

        /// <summary>Encodes a call, then overwrites its rpcvers word (bytes 8 to 11) with <paramref name="rpcVersion"/>.</summary>
        internal static byte[] EncodeWithRpcVersion(RpcMessageEnvelope call, uint rpcVersion)
        {
            byte[] encoded = RpcMessageCodec.Encode(call);
            BinaryPrimitives.WriteUInt32BigEndian(encoded.AsSpan(8, 4), rpcVersion);
            return encoded;
        }

        /// <summary>Encodes a call with an arbitrary credential body that the codec would not produce.</summary>
        internal static byte[] EncodeWithCredential(uint xid, uint program, uint version, uint procedure, uint flavor, byte[] credentialBody, byte[] arguments)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(xid);
            writer.WriteUInt32((uint)msg_type.CALL);
            writer.WriteUInt32(2);
            writer.WriteUInt32(program);
            writer.WriteUInt32(version);
            writer.WriteUInt32(procedure);
            writer.WriteUInt32(flavor);
            writer.WriteVariableOpaque(credentialBody);
            writer.WriteUInt32((uint)auth_flavor.AUTH_NONE);
            writer.WriteVariableOpaque(Array.Empty<byte>());
            byte[] header = writer.ToArray();
            byte[] message = new byte[header.Length + arguments.Length];
            header.CopyTo(message, 0);
            arguments.CopyTo(message, header.Length);
            return message;
        }

        internal Task<RpcMessageEnvelope> CallAsync(RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return CallRawAsync(RpcMessageCodec.Encode(call), 32768, cancellationToken);
        }

        /// <summary>Sends one record-marked record split into fragments of at most <paramref name="fragmentSize"/> bytes and reads the reply.</summary>
        internal async Task<RpcMessageEnvelope> CallRawAsync(byte[] message, int fragmentSize, CancellationToken cancellationToken)
        {
            await SendFramedAsync(RecordMarkingCodec.EncodeMessage(message, fragmentSize), cancellationToken).ConfigureAwait(false);
            return await _Transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        }

        internal async Task SendFramedAsync(byte[] framed, CancellationToken cancellationToken)
        {
            await _Stream.WriteAsync(framed, cancellationToken).ConfigureAwait(false);
            await _Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        internal Task<RpcMessageEnvelope> ReceiveAsync(CancellationToken cancellationToken)
        {
            return _Transport.ReceiveAsync(cancellationToken);
        }

        internal static void RequireReplyTo(RpcMessageEnvelope reply, uint xid, string subject)
        {
            if (reply.Header.xid != xid || reply.Header.body?.mtype != msg_type.REPLY)
            {
                throw new InvalidOperationException(subject + ": RFC 5531 Section 9 requires a REPLY with the call's xid " + xid
                    + "; got xid " + reply.Header.xid + " type " + reply.Header.body?.mtype + ".");
            }
        }

        internal static void RequireNullVerifier(RpcMessageEnvelope reply, string subject)
        {
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            if (verifier is null || verifier.flavor != auth_flavor.AUTH_NONE || (verifier.body?.Length ?? 0) != 0)
            {
                throw new InvalidOperationException(subject + ": the reply verifier must be AUTH_NONE with an empty body (RFC 5531 Section 10.1); got "
                    + verifier?.flavor + " with " + (verifier?.body?.Length ?? 0) + " bytes.");
            }
        }

        internal static void RequireEmptyPayload(RpcMessageEnvelope reply, string subject)
        {
            if (reply.ProcedurePayload.Length != 0)
            {
                throw new InvalidOperationException(subject + ": the reply must carry no results but carried " + reply.ProcedurePayload.Length + " bytes.");
            }
        }

        internal static void RequireRpcMismatch(RpcMessageEnvelope reply, string subject)
        {
            rejected_reply? rejected = reply.Header.body?.rbody?.rreply;
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_DENIED || rejected?.stat != reject_stat.RPC_MISMATCH
                || rejected.mismatch_info is null || rejected.mismatch_info.low != 2 || rejected.mismatch_info.high != 2)
            {
                throw new InvalidOperationException(subject + ": expected MSG_DENIED RPC_MISMATCH low 2 high 2 (RFC 5531 Section 9) but got "
                    + reply.Header.body?.rbody?.stat + " " + rejected?.stat + " " + rejected?.mismatch_info?.low + ".." + rejected?.mismatch_info?.high + ".");
            }
        }

        internal static auth_stat RequireAuthError(RpcMessageEnvelope reply, string subject, params auth_stat[] allowed)
        {
            rejected_reply? rejected = reply.Header.body?.rbody?.rreply;
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_DENIED || rejected?.stat != reject_stat.AUTH_ERROR || rejected.stat_value is null
                || Array.IndexOf(allowed, rejected.stat_value.Value) < 0)
            {
                throw new InvalidOperationException(subject + ": expected MSG_DENIED AUTH_ERROR with one of " + string.Join(", ", allowed)
                    + " but got " + reply.Header.body?.rbody?.stat + " " + rejected?.stat + " " + rejected?.stat_value
                    + " " + reply.Header.body?.rbody?.areply?.reply_data?.stat + ".");
            }

            return rejected.stat_value.Value;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _Stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (IOException)
            {
            }

            _Client.Dispose();
        }
    }
}
