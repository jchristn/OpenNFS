namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// A minimal NFSv4.2 wire client for the compliance cases: one TCP connection, AUTH_SYS root credentials, RFC 7863
    /// types, and raw COMPOUND bodies (so cases can send undefined operations or malformed arguments). It tracks one
    /// session and the sequence id of each slot (RFC 8881 2.10.6.1).
    /// </summary>
    internal sealed class Nfs42ComplianceWireClient : IAsyncDisposable
    {
        /// <summary>The NFS program number (RFC 7530 16.1).</summary>
        internal const uint NfsProgram = 100003U;

        /// <summary>The NFSv4 program version.</summary>
        internal const uint NfsVersion = 4U;

        private readonly TcpClient _TcpClient;
        private readonly RpcTcpTransport _Transport;
        private readonly uint[] _SlotSequence = new uint[16];
        private uint _NextXid = 1U;

        private Nfs42ComplianceWireClient(TcpClient tcpClient)
        {
            _TcpClient = tcpClient;
            _Transport = new RpcTcpTransport(tcpClient.GetStream());
        }

        /// <summary>Gets the client ID from the last EXCHANGE_ID.</summary>
        internal ulong ClientId { get; private set; }

        /// <summary>Gets the sequence id from the last EXCHANGE_ID (the next CREATE_SESSION csa_sequence).</summary>
        internal uint ExchangeSequence { get; private set; }

        /// <summary>Gets the session ID from the last CREATE_SESSION.</summary>
        internal byte[] SessionId { get; private set; } = Array.Empty<byte>();

        /// <summary>Gets the last EXCHANGE_ID result.</summary>
        internal EXCHANGE_ID4resok? ExchangeResult { get; private set; }

        /// <summary>Gets the last CREATE_SESSION result.</summary>
        internal CREATE_SESSION4resok? SessionResult { get; private set; }

        /// <summary>Connects to the NFSv4.2 listener.</summary>
        /// <param name="port">Port on 127.0.0.1.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The client.</returns>
        internal static async Task<Nfs42ComplianceWireClient> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient tcpClient = new TcpClient();
            try
            {
                await tcpClient.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                tcpClient.Dispose();
                throw;
            }

            return new Nfs42ComplianceWireClient(tcpClient);
        }

        /// <summary>Gets the status of an operation result.</summary>
        /// <param name="result">The result.</param>
        /// <returns>The status.</returns>
        internal static nfsstat4 StatusOf(nfs_resop4 result)
        {
            return Nfs42ComplianceStatus.Of(result);
        }

        /// <summary>Gets the RPC accept status of a reply, or null when the call was denied.</summary>
        /// <param name="reply">The reply.</param>
        /// <returns>The accept status.</returns>
        internal static accept_stat? AcceptStatusOf(RpcMessageEnvelope reply)
        {
            ArgumentNullException.ThrowIfNull(reply);
            return reply.Header.body?.rbody?.areply?.reply_data?.stat;
        }

        /// <summary>Sends one RPC call to the NFS program.</summary>
        /// <param name="procedure">Procedure number (0 NULL, 1 COMPOUND).</param>
        /// <param name="payload">Procedure arguments.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The reply.</returns>
        internal async Task<RpcMessageEnvelope> CallAsync(uint procedure, byte[] payload, CancellationToken cancellationToken)
        {
            opaque_auth credential = RpcAuthenticationCodec.CreateSystem(new authsys_parms
            {
                stamp = 1,
                machinename = "onfs-comp-v42",
                uid = 0U,
                gid = 0U,
                gids = Array.Empty<uint>(),
            });
            RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                xid: _NextXid++,
                program: NfsProgram,
                version: NfsVersion,
                procedure: procedure,
                credential: credential,
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
            await _Transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await _Transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Encodes a COMPOUND4args body from already encoded operations.</summary>
        /// <param name="tag">Tag.</param>
        /// <param name="minorVersion">Minor version.</param>
        /// <param name="operations">Encoded operations.</param>
        /// <returns>The body.</returns>
        internal static byte[] EncodeCompound(string tag, uint minorVersion, IReadOnlyList<byte[]> operations)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(tag));
            writer.WriteUInt32(minorVersion);
            writer.WriteUInt32((uint)operations.Count);
            byte[] head = writer.ToArray();
            int length = head.Length;
            for (int index = 0; index < operations.Count; index++)
            {
                length += operations[index].Length;
            }

            byte[] body = new byte[length];
            Buffer.BlockCopy(head, 0, body, 0, head.Length);
            int offset = head.Length;
            for (int index = 0; index < operations.Count; index++)
            {
                Buffer.BlockCopy(operations[index], 0, body, offset, operations[index].Length);
                offset += operations[index].Length;
            }

            return body;
        }

        /// <summary>Sends a raw COMPOUND body and decodes the COMPOUND4res.</summary>
        /// <param name="body">The COMPOUND4args bytes.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        /// <exception cref="InvalidOperationException">The call was not accepted with SUCCESS.</exception>
        internal async Task<COMPOUND4res> SendBodyAsync(byte[] body, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await CallAsync(1U, body, cancellationToken).ConfigureAwait(false);
            if (AcceptStatusOf(reply) != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("The server did not accept the COMPOUND call: " + AcceptStatusOf(reply) + ".");
            }

            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            COMPOUND4res result = COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return result;
        }

        /// <summary>Sends encoded operations as an NFSv4.2 COMPOUND.</summary>
        /// <param name="operations">Encoded operations.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal Task<COMPOUND4res> SendEncodedAsync(IReadOnlyList<byte[]> operations, CancellationToken cancellationToken)
        {
            return SendBodyAsync(EncodeCompound("compliance", 2U, operations), cancellationToken);
        }

        /// <summary>Sends typed operations as an NFSv4.2 COMPOUND.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="operations">Operations.</param>
        /// <returns>The result.</returns>
        internal Task<COMPOUND4res> SendAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            List<byte[]> encoded = new List<byte[]>();
            for (int index = 0; index < operations.Length; index++)
            {
                encoded.Add(Nfs42ComplianceXdr.Encode(operations[index]));
            }

            return SendEncodedAsync(encoded, cancellationToken);
        }

        /// <summary>Sends SEQUENCE on slot 0 followed by typed operations.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="operations">Operations after SEQUENCE.</param>
        /// <returns>The result.</returns>
        internal Task<COMPOUND4res> SendInSessionAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            nfs_argop4[] all = new nfs_argop4[operations.Length + 1];
            all[0] = NextSequence(0U, false);
            Array.Copy(operations, 0, all, 1, operations.Length);
            return SendAsync(cancellationToken, all);
        }

        /// <summary>Sends SEQUENCE on slot 0 followed by encoded operations.</summary>
        /// <param name="operations">Encoded operations after SEQUENCE.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal Task<COMPOUND4res> SendEncodedInSessionAsync(IReadOnlyList<byte[]> operations, CancellationToken cancellationToken)
        {
            List<byte[]> all = new List<byte[]> { Nfs42ComplianceXdr.Encode(NextSequence(0U, false)) };
            all.AddRange(operations);
            return SendEncodedAsync(all, cancellationToken);
        }

        /// <summary>Builds the next SEQUENCE for a slot and advances the tracked sequence id.</summary>
        /// <param name="slot">Slot.</param>
        /// <param name="cacheThis">sa_cachethis.</param>
        /// <returns>The operation.</returns>
        internal nfs_argop4 NextSequence(uint slot, bool cacheThis)
        {
            _SlotSequence[slot]++;
            return Nfs42ComplianceOps.Sequence(SessionId, slot, _SlotSequence[slot], 7U, cacheThis);
        }

        /// <summary>Gets the last sequence id sent on a slot.</summary>
        /// <param name="slot">Slot.</param>
        /// <returns>The sequence id.</returns>
        internal uint CurrentSlotSequence(uint slot)
        {
            return _SlotSequence[slot];
        }

        /// <summary>Sends EXCHANGE_ID alone and records the client ID.</summary>
        /// <param name="ownerName">Client owner.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The whole result.</returns>
        internal async Task<COMPOUND4res> ExchangeIdAsync(string ownerName, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(cancellationToken, Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes(ownerName), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, Nfs42ComplianceOps.UseNonPnfs)).ConfigureAwait(false);
            EXCHANGE_ID4resok? resok = result.status == nfsstat4.NFS4_OK ? result.resarray?[0].opexchange_id?.eir_resok4 : null;
            if (resok is not null)
            {
                ExchangeResult = resok;
                ClientId = resok.eir_clientid!.Value;
                ExchangeSequence = resok.eir_sequenceid!.Value;
            }

            return result;
        }

        /// <summary>Sends CREATE_SESSION alone for the current client ID and records the session.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The whole result.</returns>
        internal async Task<COMPOUND4res> CreateSessionAsync(CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(cancellationToken, Nfs42ComplianceOps.CreateSession(ClientId, ExchangeSequence)).ConfigureAwait(false);
            CREATE_SESSION4resok? resok = result.status == nfsstat4.NFS4_OK ? result.resarray?[0].opcreate_session?.csr_resok4 : null;
            if (resok is not null)
            {
                SessionResult = resok;
                SessionId = resok.csr_sessionid!.Value!;
                Array.Clear(_SlotSequence);
            }

            return result;
        }

        /// <summary>Runs EXCHANGE_ID and CREATE_SESSION.</summary>
        /// <param name="ownerName">Client owner.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="InvalidOperationException">Either operation failed.</exception>
        internal async Task EstablishAsync(string ownerName, CancellationToken cancellationToken)
        {
            COMPOUND4res exchange = await ExchangeIdAsync(ownerName, cancellationToken).ConfigureAwait(false);
            if (exchange.status != nfsstat4.NFS4_OK)
            {
                throw new InvalidOperationException("EXCHANGE_ID failed with " + exchange.status + ".");
            }

            COMPOUND4res session = await CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            if (session.status != nfsstat4.NFS4_OK)
            {
                throw new InvalidOperationException("CREATE_SESSION failed with " + session.status + ".");
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            _TcpClient.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
