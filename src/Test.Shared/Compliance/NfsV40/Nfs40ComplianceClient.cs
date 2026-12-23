namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A raw NFSv4.0 wire client for the compliance cases: one TCP connection, AUTH_SYS with a settable uid and gid,
    /// COMPOUND calls built from RFC 7531 types or from raw bytes, and a confirmed client ID.
    /// </summary>
    internal sealed class Nfs40ComplianceClient : IAsyncDisposable
    {
        private readonly RawRpcTestConnection _Connection;
        private uint _NextXid = 1U;

        private Nfs40ComplianceClient(RawRpcTestConnection connection)
        {
            _Connection = connection;
        }

        /// <summary>Gets or sets the XID of the next call; setting an earlier value retransmits under that XID.</summary>
        internal uint NextXid
        {
            get => _NextXid;
            set => _NextXid = value;
        }

        /// <summary>Gets or sets the AUTH_SYS uid (default 0).</summary>
        internal uint Uid { get; set; }

        /// <summary>Gets or sets the AUTH_SYS gid (default 0).</summary>
        internal uint Gid { get; set; }

        /// <summary>Gets the confirmed client ID, or 0 before <see cref="EstablishAsync(string, CancellationToken)"/>.</summary>
        internal ulong ClientId { get; private set; }

        /// <summary>Gets the SETCLIENTID confirmation verifier of the last <see cref="EstablishAsync(string, CancellationToken)"/>.</summary>
        internal byte[] Confirm { get; private set; } = Array.Empty<byte>();

        internal static async Task<Nfs40ComplianceClient> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            return new Nfs40ComplianceClient(connection);
        }

        internal async Task<RpcMessageEnvelope> CallAsync(uint program, uint version, uint procedure, byte[] payload, CancellationToken cancellationToken)
        {
            opaque_auth credential = RpcAuthenticationCodec.CreateSystem(new authsys_parms
            {
                stamp = 7U,
                machinename = "onfs-comp-v40",
                uid = Uid,
                gid = Gid,
                gids = Array.Empty<uint>(),
            });
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(_NextXid++, program, version, procedure, credential, RpcAuthenticationCodec.CreateNone(), payload);
            return await _Connection.CallAsync(call, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Calls procedure 1 (COMPOUND) with a raw payload and returns the RPC reply.</summary>
        internal Task<RpcMessageEnvelope> SendRawAsync(byte[] payload, CancellationToken cancellationToken)
        {
            return CallAsync((uint)NFS4_PROGRAM_Program.Program, (uint)NFS4_PROGRAM_Program.Version_NFS_V4, 1U, payload, cancellationToken);
        }

        internal static byte[] Encode(string tag, uint minorVersion, IReadOnlyList<nfs_argop4> operations)
        {
            XdrWriter writer = new XdrWriter();
            new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(tag) } },
                minorversion = minorVersion,
                argarray = new List<nfs_argop4>(operations).ToArray(),
            }.WriteTo(writer);
            return writer.ToArray();
        }

        internal static byte[] EncodeOperation(nfs_argop4 operation)
        {
            XdrWriter writer = new XdrWriter();
            operation.WriteTo(writer);
            return writer.ToArray();
        }

        internal static COMPOUND4res DecodeReply(RpcMessageEnvelope reply)
        {
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_ACCEPTED || reply.Header.body.rbody.areply?.reply_data?.stat != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("The COMPOUND call was not accepted with SUCCESS (RPC status " + reply.Header.body?.rbody?.areply?.reply_data?.stat + ").");
            }

            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            COMPOUND4res result = COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return result;
        }

        internal async Task<COMPOUND4res> SendRawCompoundAsync(byte[] payload, CancellationToken cancellationToken)
        {
            return DecodeReply(await SendRawAsync(payload, cancellationToken).ConfigureAwait(false));
        }

        internal Task<COMPOUND4res> SendAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return SendAsync(operations, cancellationToken);
        }

        internal Task<COMPOUND4res> SendAsync(IReadOnlyList<nfs_argop4> operations, CancellationToken cancellationToken)
        {
            return SendRawCompoundAsync(Encode("compliance", 0U, operations), cancellationToken);
        }

        /// <summary>Sends the operations after a path lookup (<c>PUTROOTFH</c>, <c>LOOKUP</c>...).</summary>
        internal Task<COMPOUND4res> SendAtAsync(string path, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            List<nfs_argop4> all = Nfs40Ops.Path(path);
            all.AddRange(operations);
            return SendAsync(all, cancellationToken);
        }

        /// <summary>Gets the filehandle of a path.</summary>
        internal async Task<byte[]> GetHandleAsync(string path, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAtAsync(path, cancellationToken, Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(result, "GETFH of " + path);
            return Nfs40Check.Last(result).opgetfh!.resok4!.@object!.Value!;
        }

        /// <summary>SETCLIENTID and SETCLIENTID_CONFIRM; sets <see cref="ClientId"/>.</summary>
        internal Task<ulong> EstablishAsync(string identity, CancellationToken cancellationToken)
        {
            return EstablishCoreAsync(Nfs40Ops.SetClientId(identity, Encoding.ASCII.GetBytes("verf0001")), cancellationToken);
        }

        /// <summary>SETCLIENTID naming <paramref name="callback"/> and SETCLIENTID_CONFIRM; sets <see cref="ClientId"/>.</summary>
        internal Task<ulong> EstablishAsync(string identity, cb_client4 callback, CancellationToken cancellationToken)
        {
            nfs_argop4 setClientId = Nfs40Ops.SetClientId(identity, Encoding.ASCII.GetBytes("verf0001"));
            setClientId.opsetclientid!.callback = callback;
            return EstablishCoreAsync(setClientId, cancellationToken);
        }

        private async Task<ulong> EstablishCoreAsync(nfs_argop4 setClientId, CancellationToken cancellationToken)
        {
            COMPOUND4res set = await SendAsync(cancellationToken, setClientId).ConfigureAwait(false);
            Nfs40Check.Ok(set, "SETCLIENTID");
            SETCLIENTID4resok resok = set.resarray![0].opsetclientid!.resok4!;
            ulong clientId = resok.clientid!.Value;
            byte[] confirm = resok.setclientid_confirm!.Value!;
            COMPOUND4res confirmed = await SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(clientId, confirm)).ConfigureAwait(false);
            Nfs40Check.Ok(confirmed, "SETCLIENTID_CONFIRM");
            ClientId = clientId;
            Confirm = confirm;
            return clientId;
        }

        /// <summary>
        /// Opens (optionally creating) <c>directory/name</c>, confirms the open when the server asks for it, and returns the
        /// confirmed open. The open-owner seqid starts at <paramref name="seqid"/>.
        /// </summary>
        internal async Task<Nfs40OpenedFile> OpenAsync(string directory, string name, string owner, uint seqid, uint access, uint deny, bool create, CancellationToken cancellationToken)
        {
            COMPOUND4res opened = await SendAtAsync(
                directory,
                cancellationToken,
                Nfs40Ops.Open(ClientId, owner, seqid, access, deny, name, create),
                Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "OPEN of " + name);
            OPEN4resok resok = Nfs40Check.Find(opened, nfs_opnum4.OP_OPEN).opopen!.resok4!;
            byte[] handle = Nfs40Check.Last(opened).opgetfh!.resok4!.@object!.Value!;
            stateid4 stateId = resok.stateid!;
            uint next = seqid + 1U;
            if ((resok.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0U)
            {
                COMPOUND4res confirmed = await SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(stateId, next)).ConfigureAwait(false);
                Nfs40Check.Ok(confirmed, "OPEN_CONFIRM");
                stateId = confirmed.resarray![1].opopen_confirm!.resok4!.open_stateid!;
                next++;
            }

            return new Nfs40OpenedFile(handle, stateId, next, resok);
        }

        /// <summary>
        /// Opens the file again with the same open-owner, which upgrades the open (RFC 7530 9.11) and adds the mode to the
        /// OPENs in effect an OPEN_DOWNGRADE may return to (16.19.4). Updates the stateid and seqid of <paramref name="opened"/>.
        /// </summary>
        internal async Task ReopenAsync(Nfs40OpenedFile opened, string directory, string name, string owner, uint access, uint deny, CancellationToken cancellationToken)
        {
            COMPOUND4res reopened = await SendAtAsync(
                directory,
                cancellationToken,
                Nfs40Ops.Open(ClientId, owner, opened.NextSeqid++, access, deny, name, false)).ConfigureAwait(false);
            Nfs40Check.Ok(reopened, "OPEN again of " + name);
            opened.StateId = Nfs40Check.Find(reopened, nfs_opnum4.OP_OPEN).opopen!.resok4!.stateid!;
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return _Connection.DisposeAsync();
        }
    }
}
