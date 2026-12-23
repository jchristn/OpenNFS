namespace Test.Shared.Infrastructure
{
    using System;
    using System.Text;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using V42 = OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// An NFSv4.1 or NFSv4.2 session (RFC 8881, RFC 7862) driven through a caller-supplied COMPOUND sender, as the
    /// RPCSEC_GSS tests run it: EXCHANGE_ID, CREATE_SESSION, then SEQUENCE-led COMPOUNDs for SECINFO_NO_NAME and READ.
    /// </summary>
    internal sealed class HardeningGssNfs41Payloads
    {
        private readonly Func<byte[], Task<byte[]>> _Send;
        private readonly uint _MinorVersion;
        private byte[] _SessionId = Array.Empty<byte>();
        private uint _SlotSequence;

        internal HardeningGssNfs41Payloads(Func<byte[], Task<byte[]>> send, uint minorVersion)
        {
            _Send = send;
            _MinorVersion = minorVersion;
        }

        internal async Task OpenSessionAsync(byte ownerSeed)
        {
            COMPOUND4res exchange = await RunAsync(new nfs_argop4
            {
                argop = nfs_opnum4.OP_EXCHANGE_ID,
                opexchange_id = new EXCHANGE_ID4args
                {
                    eia_clientowner = new client_owner4
                    {
                        co_verifier = new verifier4 { Value = new byte[] { 1, 2, 3, 4, 5, 6, 7, ownerSeed } },
                        co_ownerid = Encoding.ASCII.GetBytes("opennfs-gss-test-" + ownerSeed),
                    },
                    eia_flags = 0U,
                    eia_state_protect = new state_protect4_a { spa_how = state_protect_how4.SP4_NONE },
                    eia_client_impl_id = Array.Empty<nfs_impl_id4>(),
                },
            }).ConfigureAwait(false);
            EXCHANGE_ID4resok exchangeResult = exchange.resarray?[0].opexchange_id?.eir_resok4
                ?? throw new InvalidOperationException("EXCHANGE_ID failed with " + exchange.status + ".");

            channel_attrs4 attributes = new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = 0U },
                ca_maxrequestsize = new count4 { Value = 1024U * 1024U },
                ca_maxresponsesize = new count4 { Value = 1024U * 1024U },
                ca_maxresponsesize_cached = new count4 { Value = 64U * 1024U },
                ca_maxoperations = new count4 { Value = 16U },
                ca_maxrequests = new count4 { Value = 1U },
                ca_rdma_ird = Array.Empty<uint>(),
            };
            COMPOUND4res create = await RunAsync(new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE_SESSION,
                opcreate_session = new CREATE_SESSION4args
                {
                    csa_clientid = exchangeResult.eir_clientid,
                    csa_sequence = exchangeResult.eir_sequenceid,
                    csa_flags = 0U,
                    csa_fore_chan_attrs = attributes,
                    csa_back_chan_attrs = attributes,
                    csa_cb_program = 0x40000000U,
                    csa_sec_parms = new[] { new callback_sec_parms4 { cb_secflavor = 0U } },
                },
            }).ConfigureAwait(false);
            _SessionId = create.resarray?[0].opcreate_session?.csr_resok4?.csr_sessionid?.Value
                ?? throw new InvalidOperationException("CREATE_SESSION failed with " + create.status + ".");
        }

        internal async Task<secinfo4[]> SecurityInfoNoNameAsync()
        {
            COMPOUND4res reply = await RunAsync(
                Sequence(),
                new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH },
                new nfs_argop4 { argop = nfs_opnum4.OP_SECINFO_NO_NAME, opsecinfo_no_name = new SECINFO_NO_NAME4args { Value = secinfo_style4.SECINFO_STYLE4_CURRENT_FH } }).ConfigureAwait(false);
            secinfo4[]? flavors = reply.status == nfsstat4.NFS4_OK ? reply.resarray?[2].opsecinfo_no_name?.Value?.resok4?.Value : null;
            return flavors ?? throw new InvalidOperationException("NFSv4." + _MinorVersion + " SECINFO_NO_NAME failed with " + reply.status + " (" + string.Join(",", System.Linq.Enumerable.Select(reply.resarray ?? Array.Empty<nfs_resop4>(), op => op.resop.ToString())) + ").");
        }

        internal async Task<byte[]> ReadFileAsync(string file, uint count)
        {
            COMPOUND4res reply = await RunAsync(
                Sequence(),
                new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH },
                new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component(file) } },
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args { stateid = new stateid4 { seqid = 0U, other = new byte[12] }, offset = new offset4 { Value = 0UL }, count = new count4 { Value = count } },
                }).ConfigureAwait(false);
            byte[]? data = reply.status == nfsstat4.NFS4_OK ? reply.resarray?[3].opread?.resok4?.data : null;
            return data ?? throw new InvalidOperationException("The READ COMPOUND failed with " + reply.status + ".");
        }

        /// <summary>
        /// NFSv4.2 SEQUENCE, PUTROOTFH, LOOKUP, READ_PLUS (RFC 7862 Section 15.10) with the anonymous stateid; returns the
        /// data segments joined, or null when the
        /// export has no sparse-file host and READ_PLUS is NFS4ERR_NOTSUPP after LOOKUP succeeded.
        /// </summary>
        internal async Task<byte[]?> ReadPlusFileAsync(string file, uint count)
        {
            _SlotSequence++;
            V42.nfs_argop4[] operations = new[]
            {
                new V42.nfs_argop4
                {
                    argop = V42.nfs_opnum4.OP_SEQUENCE,
                    opsequence = new V42.SEQUENCE4args
                    {
                        sa_sessionid = new V42.sessionid4 { Value = _SessionId },
                        sa_sequenceid = new V42.sequenceid4 { Value = _SlotSequence },
                        sa_slotid = new V42.slotid4 { Value = 0U },
                        sa_highest_slotid = new V42.slotid4 { Value = 0U },
                        sa_cachethis = false,
                    },
                },
                new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_PUTROOTFH },
                new V42.nfs_argop4
                {
                    argop = V42.nfs_opnum4.OP_LOOKUP,
                    oplookup = new V42.LOOKUP4args { objname = new V42.component4 { Value = new V42.utf8str_cs { Value = new V42.utf8string { Value = Encoding.UTF8.GetBytes(file) } } } },
                },
                new V42.nfs_argop4
                {
                    argop = V42.nfs_opnum4.OP_READ_PLUS,
                    opread_plus = new V42.READ_PLUS4args
                    {
                        rpa_stateid = new V42.stateid4 { seqid = 0U, other = new byte[12] },
                        rpa_offset = new V42.offset4 { Value = 0UL },
                        rpa_count = new V42.count4 { Value = count },
                    },
                },
            };
            XdrWriter writer = new XdrWriter();
            new V42.COMPOUND4args
            {
                tag = new V42.utf8str_cs { Value = new V42.utf8string { Value = Encoding.UTF8.GetBytes("gss") } },
                minorversion = 2U,
                argarray = operations,
            }.WriteTo(writer);
            byte[] results = await _Send(writer.ToArray()).ConfigureAwait(false);
            XdrReader reader = new XdrReader(results);
            V42.COMPOUND4res reply = V42.COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            V42.nfs_resop4[] results4 = reply.resarray ?? Array.Empty<V42.nfs_resop4>();
            if (results4.Length == 4 && results4[2].oplookup?.status == V42.nfsstat4.NFS4_OK && results4[3].opread_plus?.rp_status == V42.nfsstat4.NFS4ERR_NOTSUPP)
            {
                // The export has no sparse-file host, so READ_PLUS is NFS4ERR_NOTSUPP; the COMPOUND still went through the
                // session and every operation before READ_PLUS succeeded.
                return null;
            }

            V42.read_plus_res4? read = reply.status == V42.nfsstat4.NFS4_OK ? reply.resarray?[3].opread_plus?.rp_resok4 : null;
            if (read is null)
            {
                throw new InvalidOperationException("The READ_PLUS COMPOUND failed with " + reply.status + " (" + string.Join(",", System.Linq.Enumerable.Select(reply.resarray ?? Array.Empty<V42.nfs_resop4>(), op => op.resop.ToString())) + ").");
            }

            System.IO.MemoryStream data = new System.IO.MemoryStream();
            foreach (V42.read_plus_content content in read.rpr_contents ?? Array.Empty<V42.read_plus_content>())
            {
                data.Write(content.rpc_data?.d_data ?? Array.Empty<byte>());
            }

            return data.ToArray();
        }

        internal static string Describe(secinfo4[] flavors)
        {
            StringBuilder text = new StringBuilder();
            foreach (secinfo4 flavor in flavors)
            {
                text.Append(flavor.flavor);
                if (flavor.flavor_info is not null)
                {
                    text.Append('(').Append(Convert.ToHexString(flavor.flavor_info.oid?.Value ?? Array.Empty<byte>()))
                        .Append(",qop=").Append(flavor.flavor_info.qop?.Value).Append(",svc=").Append(flavor.flavor_info.service).Append(')');
                }

                text.Append(' ');
            }

            return text.ToString().Trim();
        }

        private nfs_argop4 Sequence()
        {
            _SlotSequence++;
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SEQUENCE,
                opsequence = new SEQUENCE4args
                {
                    sa_sessionid = new sessionid4 { Value = _SessionId },
                    sa_sequenceid = new sequenceid4 { Value = _SlotSequence },
                    sa_slotid = new slotid4 { Value = 0U },
                    sa_highest_slotid = new slotid4 { Value = 0U },
                    sa_cachethis = false,
                },
            };
        }

        private async Task<COMPOUND4res> RunAsync(params nfs_argop4[] operations)
        {
            XdrWriter writer = new XdrWriter();
            new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("gss") } },
                minorversion = _MinorVersion,
                argarray = operations,
            }.WriteTo(writer);
            byte[] results = await _Send(writer.ToArray()).ConfigureAwait(false);
            XdrReader reader = new XdrReader(results);
            COMPOUND4res reply = COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return reply;
        }

        private static component4 Component(string name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }
    }
}
