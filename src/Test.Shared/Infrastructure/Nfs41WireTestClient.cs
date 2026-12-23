namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// A minimal NFSv4.1 client for wire tests: one TCP connection, AUTH_SYS credentials, and a session whose
    /// slot sequence ids it tracks (RFC 8881 Section 2.10.6.1).
    /// </summary>
    internal sealed class Nfs41WireTestClient : IAsyncDisposable
    {
        private const uint NfsProgram = 100003U;
        private const uint NfsVersion = 4U;

        private readonly TcpClient _TcpClient;
        private readonly RpcTcpTransport _Transport;
        private readonly uint[] _SlotSequence = new uint[16];
        private uint _NextXid = 1;

        private Nfs41WireTestClient(TcpClient tcpClient)
            : this(tcpClient, tcpClient.GetStream())
        {
        }

        private Nfs41WireTestClient(TcpClient tcpClient, Stream stream)
        {
            _TcpClient = tcpClient;
            _Transport = new RpcTcpTransport(stream);
        }

        internal uint Uid { get; set; }

        internal uint Gid { get; set; }

        internal bool UseAuthNone { get; set; }

        /// <summary>The COMPOUND minor version this client sends: 1 (the default), or 2 for NFSv4.2 (RFC 7862).</summary>
        internal uint MinorVersion { get; set; } = 1U;

        internal ulong ClientId { get; private set; }

        internal uint CreateSessionSequence { get; private set; }

        internal byte[] SessionId { get; private set; } = Array.Empty<byte>();

        internal byte[] OwnerId { get; private set; } = Array.Empty<byte>();

        internal byte[] Verifier { get; private set; } = new byte[8];

        internal static async Task<Nfs41WireTestClient> ConnectAsync(int port, CancellationToken cancellationToken)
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

            return new Nfs41WireTestClient(tcpClient);
        }

        /// <summary>
        /// Connects and upgrades the connection to RPC-with-TLS (RFC 9289) with the AUTH_TLS probe before any NFS call.
        /// </summary>
        internal static async Task<Nfs41WireTestClient> ConnectTlsAsync(int port, RpcTlsClientOptions tls, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(tls);
            TcpClient tcpClient = new TcpClient();
            try
            {
                await tcpClient.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(tcpClient.GetStream(), NfsProgram, NfsVersion, tls, cancellationToken).ConfigureAwait(false);
                return new Nfs41WireTestClient(tcpClient, connection.Stream);
            }
            catch
            {
                tcpClient.Dispose();
                throw;
            }
        }

        internal static nfsstat4 StatusOf(nfs_resop4 result)
        {
            return OpenNFS.Server.Internal.V41.Nfs41ResultFactory.GetStatus(result);
        }

        internal async Task<RpcMessageEnvelope> SendRawAsync(byte[] payload, CancellationToken cancellationToken)
        {
            opaque_auth credential = UseAuthNone
                ? RpcAuthenticationCodec.CreateNone()
                : RpcAuthenticationCodec.CreateSystem(new authsys_parms
                {
                    stamp = 1,
                    machinename = "nfs41-wire-test",
                    uid = Uid,
                    gid = Gid,
                    gids = Array.Empty<uint>(),
                });
            RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                xid: _NextXid++,
                program: (uint)NFS4_PROGRAM_Program.Program,
                version: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                procedure: (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND,
                credential: credential,
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
            await _Transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await _Transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        }

        internal async Task<byte[]> SendRawCompoundAsync(byte[] payload, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await SendRawAsync(payload, cancellationToken).ConfigureAwait(false);
            if (reply.Header.body?.rbody?.areply?.reply_data?.stat != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("The server did not accept the COMPOUND call.");
            }

            return reply.ProcedurePayload.ToArray();
        }

        internal async Task<COMPOUND4res> SendAsync(IReadOnlyList<nfs_argop4> operations, CancellationToken cancellationToken)
        {
            return await SendAsync(operations, MinorVersion, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<COMPOUND4res> SendAsync(IReadOnlyList<nfs_argop4> operations, uint minorVersion, CancellationToken cancellationToken)
        {
            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("wire") } },
                minorversion = minorVersion,
                argarray = new List<nfs_argop4>(operations).ToArray(),
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            byte[] reply = await SendRawCompoundAsync(writer.ToArray(), cancellationToken).ConfigureAwait(false);
            return Decode(reply);
        }

        internal static COMPOUND4res Decode(byte[] reply)
        {
            XdrReader reader = new XdrReader(reply);
            COMPOUND4res value = COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return value;
        }

        internal async Task<EXCHANGE_ID4resok> ExchangeIdAsync(byte[] ownerId, byte[] verifier, uint flags, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(new[] { Nfs41WireOps.ExchangeId(ownerId, verifier, flags) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(result, 0, nfsstat4.NFS4_OK, "EXCHANGE_ID");
            EXCHANGE_ID4resok resok = result.resarray![0].opexchange_id!.eir_resok4!;
            ClientId = resok.eir_clientid!.Value;
            CreateSessionSequence = resok.eir_sequenceid!.Value;
            OwnerId = ownerId;
            Verifier = verifier;
            return resok;
        }

        internal async Task<CREATE_SESSION4resok> CreateSessionAsync(CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                new[] { Nfs41WireOps.CreateSession(ClientId, CreateSessionSequence, 0) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(result, 0, nfsstat4.NFS4_OK, "CREATE_SESSION");
            CREATE_SESSION4resok resok = result.resarray![0].opcreate_session!.csr_resok4!;
            CreateSessionSequence++;
            SessionId = resok.csr_sessionid!.Value!;
            Array.Clear(_SlotSequence);
            return resok;
        }

        /// <summary>
        /// EXCHANGE_ID, CREATE_SESSION, then RECLAIM_COMPLETE so non-reclaim OPEN and LOCK are allowed (RFC 8881 Section 18.51.3).
        /// </summary>
        internal async Task EstablishAsync(string ownerName, CancellationToken cancellationToken)
        {
            await EstablishWithoutReclaimCompleteAsync(ownerName, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
        }

        internal async Task EstablishWithoutReclaimCompleteAsync(string ownerName, CancellationToken cancellationToken)
        {
            byte[] verifier = Guid.NewGuid().ToByteArray().AsSpan(0, 8).ToArray();
            await ExchangeIdAsync(Encoding.UTF8.GetBytes(ownerName), verifier, 0, cancellationToken).ConfigureAwait(false);
            await CreateSessionAsync(cancellationToken).ConfigureAwait(false);
        }

        internal nfs_argop4 NextSequence(uint slot, bool cacheThis)
        {
            _SlotSequence[slot]++;
            return Nfs41WireOps.Sequence(SessionId, slot, _SlotSequence[slot], cacheThis);
        }

        internal uint CurrentSlotSequence(uint slot)
        {
            return _SlotSequence[slot];
        }

        internal void SetSlotSequence(uint slot, uint value)
        {
            _SlotSequence[slot] = value;
        }

        internal async Task<COMPOUND4res> SendInSessionAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            List<nfs_argop4> list = new List<nfs_argop4> { NextSequence(0, false) };
            list.AddRange(operations);
            return await SendAsync(list, cancellationToken).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync()
        {
            _TcpClient.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
