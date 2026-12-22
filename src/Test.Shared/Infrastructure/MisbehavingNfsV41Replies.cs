namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Minimal well-formed NFSv4.1 COMPOUND replies (EXCHANGE_ID, CREATE_SESSION, SEQUENCE, BIND_CONN_TO_SESSION) for scripts of a
    /// <see cref="MisbehavingRpcServer"/>, so a client session can be established against the fake server around the misbehavior.
    /// The same wire format serves NFSv4.2 (minor version 2) session establishment.
    /// </summary>
    internal static class MisbehavingNfsV41Replies
    {
        internal const ulong ClientId = 0x0102030405060708UL;

        internal static readonly byte[] SessionId = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        /// <summary>
        /// Reads the first operation number of the COMPOUND carried by <paramref name="call"/>.
        /// </summary>
        internal static nfs_opnum4 ReadFirstOperation(RpcMessageEnvelope call)
        {
            XdrReader reader = new XdrReader(call.ProcedurePayload);
            reader.ReadVariableOpaque();
            reader.ReadUInt32();
            uint count = reader.ReadUInt32();
            if (count == 0)
            {
                return nfs_opnum4.OP_ILLEGAL;
            }

            return (nfs_opnum4)reader.ReadUInt32();
        }

        /// <summary>
        /// Builds the COMPOUND4res payload a well-behaved server returns for <paramref name="call"/>.
        /// </summary>
        internal static byte[] BuildReplyPayload(RpcMessageEnvelope call)
        {
            nfs_opnum4 operation = ReadFirstOperation(call);
            nfs_resop4 result = operation switch
            {
                nfs_opnum4.OP_EXCHANGE_ID => new nfs_resop4
                {
                    resop = nfs_opnum4.OP_EXCHANGE_ID,
                    opexchange_id = new EXCHANGE_ID4res
                    {
                        eir_status = nfsstat4.NFS4_OK,
                        eir_resok4 = new EXCHANGE_ID4resok
                        {
                            eir_clientid = new clientid4 { Value = ClientId },
                            eir_sequenceid = new sequenceid4 { Value = 1 },
                            eir_flags = 0x00010000U,
                            eir_state_protect = new state_protect4_r { spr_how = state_protect_how4.SP4_NONE },
                            eir_server_owner = new server_owner4 { so_minor_id = 0, so_major_id = new byte[] { 0x46, 0x41, 0x4B, 0x45 } },
                            eir_server_scope = new byte[] { 0x46, 0x41, 0x4B, 0x45 },
                            eir_server_impl_id = Array.Empty<nfs_impl_id4>(),
                        },
                    },
                },
                nfs_opnum4.OP_CREATE_SESSION => new nfs_resop4
                {
                    resop = nfs_opnum4.OP_CREATE_SESSION,
                    opcreate_session = new CREATE_SESSION4res
                    {
                        csr_status = nfsstat4.NFS4_OK,
                        csr_resok4 = new CREATE_SESSION4resok
                        {
                            csr_sessionid = new sessionid4 { Value = SessionId },
                            csr_sequence = new sequenceid4 { Value = 1 },
                            csr_flags = 0,
                            csr_fore_chan_attrs = CreateChannelAttributes(),
                            csr_back_chan_attrs = CreateChannelAttributes(),
                        },
                    },
                },
                nfs_opnum4.OP_SEQUENCE => new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SEQUENCE,
                    opsequence = new SEQUENCE4res
                    {
                        sr_status = nfsstat4.NFS4_OK,
                        sr_resok4 = new SEQUENCE4resok
                        {
                            sr_sessionid = new sessionid4 { Value = SessionId },
                            sr_sequenceid = new sequenceid4 { Value = 1 },
                            sr_slotid = new slotid4 { Value = 0 },
                            sr_highest_slotid = new slotid4 { Value = 7 },
                            sr_target_highest_slotid = new slotid4 { Value = 7 },
                            sr_status_flags = 0,
                        },
                    },
                },
                nfs_opnum4.OP_BIND_CONN_TO_SESSION => new nfs_resop4
                {
                    resop = nfs_opnum4.OP_BIND_CONN_TO_SESSION,
                    opbind_conn_to_session = new BIND_CONN_TO_SESSION4res
                    {
                        bctsr_status = nfsstat4.NFS4_OK,
                        bctsr_resok4 = new BIND_CONN_TO_SESSION4resok
                        {
                            bctsr_sessid = new sessionid4 { Value = SessionId },
                            bctsr_dir = channel_dir_from_server4.CDFS4_FORE,
                            bctsr_use_conn_in_rdma_mode = false,
                        },
                    },
                },
                _ => new nfs_resop4
                {
                    resop = nfs_opnum4.OP_ILLEGAL,
                    opillegal = new ILLEGAL4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL },
                },
            };

            COMPOUND4res compound = new COMPOUND4res
            {
                status = result.resop == nfs_opnum4.OP_ILLEGAL ? nfsstat4.NFS4ERR_OP_ILLEGAL : nfsstat4.NFS4_OK,
                tag = new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } },
                resarray = new[] { result },
            };

            XdrWriter writer = new XdrWriter();
            compound.WriteTo(writer);
            return writer.ToArray();
        }

        /// <summary>
        /// Answers <paramref name="call"/> the way a well-behaved server would.
        /// </summary>
        internal static Task ReplyWellAsync(MisbehavingRpcServerConnection connection, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return connection.SendSuccessReplyAsync(call.Header.xid, BuildReplyPayload(call), cancellationToken);
        }

        /// <summary>
        /// Answers every call on the connection well until the client closes it.
        /// </summary>
        internal static async Task ServeWellAsync(MisbehavingRpcServerConnection connection, CancellationToken cancellationToken)
        {
            while (true)
            {
                RpcMessageEnvelope? call = await connection.ReadCallAsync(cancellationToken).ConfigureAwait(false);
                if (call is null)
                {
                    return;
                }

                await ReplyWellAsync(connection, call, cancellationToken).ConfigureAwait(false);
            }
        }

        private static channel_attrs4 CreateChannelAttributes()
        {
            return new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = 0 },
                ca_maxrequestsize = new count4 { Value = 1048576 },
                ca_maxresponsesize = new count4 { Value = 1048576 },
                ca_maxresponsesize_cached = new count4 { Value = 65536 },
                ca_maxoperations = new count4 { Value = 16 },
                ca_maxrequests = new count4 { Value = 8 },
                ca_rdma_ird = Array.Empty<uint>(),
            };
        }
    }
}
