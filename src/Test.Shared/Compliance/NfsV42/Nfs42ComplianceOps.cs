namespace Test.Shared.Compliance
{
    using System;
    using System.Text;
    using OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// Typed NFSv4.2 operation arguments (RFC 7863 types) for the compliance cases.
    /// </summary>
    internal static class Nfs42ComplianceOps
    {
        /// <summary>EXCHGID4_FLAG_USE_NON_PNFS (RFC 8881 18.35.1).</summary>
        internal const uint UseNonPnfs = 0x00010000U;

        /// <summary>EXCHGID4_FLAG_MASK_PNFS (RFC 8881 18.35.1).</summary>
        internal const uint PnfsRoleMask = 0x00070000U;

        /// <summary>The all-zero anonymous stateid (RFC 8881 8.2.3).</summary>
        internal static stateid4 AnonymousStateId()
        {
            return new stateid4 { seqid = 0U, other = new byte[12] };
        }

        internal static nfs_argop4 ExchangeId(byte[] ownerId, byte[] verifier, uint flags)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_EXCHANGE_ID,
                opexchange_id = new EXCHANGE_ID4args
                {
                    eia_clientowner = new client_owner4 { co_verifier = new verifier4 { Value = verifier }, co_ownerid = ownerId },
                    eia_flags = flags,
                    eia_state_protect = new state_protect4_a { spa_how = state_protect_how4.SP4_NONE },
                    eia_client_impl_id = Array.Empty<nfs_impl_id4>(),
                },
            };
        }

        internal static nfs_argop4 CreateSession(ulong clientId, uint sequence)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE_SESSION,
                opcreate_session = new CREATE_SESSION4args
                {
                    csa_clientid = new clientid4 { Value = clientId },
                    csa_sequence = new sequenceid4 { Value = sequence },
                    csa_flags = 0U,
                    csa_fore_chan_attrs = Channel(8U),
                    csa_back_chan_attrs = Channel(1U),
                    csa_cb_program = 0x40000000U,
                    csa_sec_parms = new[] { new callback_sec_parms4 { cb_secflavor = 0U } },
                },
            };
        }

        internal static channel_attrs4 Channel(uint slots)
        {
            return new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = 0U },
                ca_maxrequestsize = new count4 { Value = 1048576U },
                ca_maxresponsesize = new count4 { Value = 1048576U },
                ca_maxresponsesize_cached = new count4 { Value = 65536U },
                ca_maxoperations = new count4 { Value = 16U },
                ca_maxrequests = new count4 { Value = slots },
                ca_rdma_ird = Array.Empty<uint>(),
            };
        }

        internal static nfs_argop4 Sequence(byte[] sessionId, uint slot, uint sequence, uint highestSlot, bool cacheThis)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SEQUENCE,
                opsequence = new SEQUENCE4args
                {
                    sa_sessionid = new sessionid4 { Value = sessionId },
                    sa_sequenceid = new sequenceid4 { Value = sequence },
                    sa_slotid = new slotid4 { Value = slot },
                    sa_highest_slotid = new slotid4 { Value = highestSlot },
                    sa_cachethis = cacheThis,
                },
            };
        }

        internal static nfs_argop4 DestroySession(byte[] sessionId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DESTROY_SESSION, opdestroy_session = new DESTROY_SESSION4args { dsa_sessionid = new sessionid4 { Value = sessionId } } };
        }

        internal static nfs_argop4 DestroyClientId(ulong clientId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DESTROY_CLIENTID, opdestroy_clientid = new DESTROY_CLIENTID4args { dca_clientid = new clientid4 { Value = clientId } } };
        }

        internal static nfs_argop4 BindConnection(byte[] sessionId, channel_dir_from_client4 direction)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_BIND_CONN_TO_SESSION,
                opbind_conn_to_session = new BIND_CONN_TO_SESSION4args { bctsa_sessid = new sessionid4 { Value = sessionId }, bctsa_dir = direction, bctsa_use_conn_in_rdma_mode = false },
            };
        }

        internal static nfs_argop4 PutRootFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH };
        }

        internal static nfs_argop4 SaveFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SAVEFH };
        }

        internal static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        internal static nfs_argop4 Lookup(string name)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOOKUP,
                oplookup = new LOOKUP4args { objname = new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } } },
            };
        }

        internal static nfs_argop4 Allocate(ulong offset, ulong length)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_ALLOCATE,
                opallocate = new ALLOCATE4args { aa_stateid = AnonymousStateId(), aa_offset = new offset4 { Value = offset }, aa_length = new length4 { Value = length } },
            };
        }

        internal static nfs_argop4 Deallocate(ulong offset, ulong length)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_DEALLOCATE,
                opdeallocate = new DEALLOCATE4args { da_stateid = AnonymousStateId(), da_offset = new offset4 { Value = offset }, da_length = new length4 { Value = length } },
            };
        }

        internal static nfs_argop4 Seek(ulong offset, data_content4 what)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SEEK,
                opseek = new SEEK4args { sa_stateid = AnonymousStateId(), sa_offset = new offset4 { Value = offset }, sa_what = what },
            };
        }

        internal static nfs_argop4 ReadPlus(ulong offset, uint count)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_READ_PLUS,
                opread_plus = new READ_PLUS4args { rpa_stateid = AnonymousStateId(), rpa_offset = new offset4 { Value = offset }, rpa_count = new count4 { Value = count } },
            };
        }

        internal static nfs_argop4 Copy(ulong sourceOffset, ulong destinationOffset, ulong count, bool consecutive, bool synchronous, netloc4[] sourceServers)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_COPY,
                opcopy = new COPY4args
                {
                    ca_src_stateid = AnonymousStateId(),
                    ca_dst_stateid = AnonymousStateId(),
                    ca_src_offset = new offset4 { Value = sourceOffset },
                    ca_dst_offset = new offset4 { Value = destinationOffset },
                    ca_count = new length4 { Value = count },
                    ca_consecutive = consecutive,
                    ca_synchronous = synchronous,
                    ca_source_server = sourceServers,
                },
            };
        }

        internal static nfs_argop4 Clone(ulong sourceOffset, ulong destinationOffset, ulong count)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CLONE,
                opclone = new CLONE4args
                {
                    cl_src_stateid = AnonymousStateId(),
                    cl_dst_stateid = AnonymousStateId(),
                    cl_src_offset = new offset4 { Value = sourceOffset },
                    cl_dst_offset = new offset4 { Value = destinationOffset },
                    cl_count = new length4 { Value = count },
                },
            };
        }

        internal static nfs_argop4 IoAdvise(ulong offset, ulong count, uint hintWord)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_IO_ADVISE,
                opio_advise = new IO_ADVISE4args
                {
                    iaa_stateid = AnonymousStateId(),
                    iaa_offset = new offset4 { Value = offset },
                    iaa_count = new length4 { Value = count },
                    iaa_hints = new bitmap4 { Value = new[] { hintWord } },
                },
            };
        }

        internal static netloc4 NameLocation(string name)
        {
            return new netloc4 { nl_type = netloc_type4.NL4_NAME, nl_name = new utf8str_cis { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }
    }
}
