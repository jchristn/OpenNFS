namespace Test.Shared.Infrastructure
{
    using System;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Builders for NFSv4.1 COMPOUND operations used by the server wire tests.
    /// </summary>
    internal static class Nfs41WireOps
    {
        internal const uint ShareAccessRead = 1;
        internal const uint ShareAccessWrite = 2;
        internal const uint ShareAccessBoth = 3;
        internal const uint ShareDenyNone = 0;
        internal const uint ShareDenyRead = 1;
        internal const uint ShareDenyWrite = 2;
        internal const uint ShareDenyBoth = 3;
        internal const uint WantNoDelegation = 0x0400;

        internal static component4 Component(string name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }

        internal static stateid4 StateId(uint seqid, byte[] other)
        {
            return new stateid4 { seqid = seqid, other = other };
        }

        internal static stateid4 Anonymous()
        {
            return StateId(0, new byte[12]);
        }

        internal static stateid4 Bypass()
        {
            byte[] other = new byte[12];
            Array.Fill(other, (byte)0xFF);
            return StateId(uint.MaxValue, other);
        }

        internal static stateid4 CurrentMarker()
        {
            return StateId(1, new byte[12]);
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

        internal static nfs_argop4 CreateSession(ulong clientId, uint sequence, uint flags)
        {
            return CreateSession(clientId, sequence, flags, 4, 1024 * 1024);
        }

        internal static nfs_argop4 CreateSession(ulong clientId, uint sequence, uint flags, uint slots, uint maximumRequestSize)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE_SESSION,
                opcreate_session = new CREATE_SESSION4args
                {
                    csa_clientid = new clientid4 { Value = clientId },
                    csa_sequence = new sequenceid4 { Value = sequence },
                    csa_flags = flags,
                    csa_fore_chan_attrs = ChannelAttributes(slots, maximumRequestSize),
                    csa_back_chan_attrs = ChannelAttributes(1, 4096),
                    csa_cb_program = 0x40000000u,
                    csa_sec_parms = new[] { new callback_sec_parms4 { cb_secflavor = 0 } },
                },
            };
        }

        internal static channel_attrs4 ChannelAttributes(uint slots, uint maximumRequestSize)
        {
            return new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = 0 },
                ca_maxrequestsize = new count4 { Value = maximumRequestSize },
                ca_maxresponsesize = new count4 { Value = maximumRequestSize },
                ca_maxresponsesize_cached = new count4 { Value = 8192 },
                ca_maxoperations = new count4 { Value = 16 },
                ca_maxrequests = new count4 { Value = slots },
                ca_rdma_ird = Array.Empty<uint>(),
            };
        }

        internal static nfs_argop4 Sequence(byte[] sessionId, uint slot, uint sequence, bool cacheThis)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SEQUENCE,
                opsequence = new SEQUENCE4args
                {
                    sa_sessionid = new sessionid4 { Value = sessionId },
                    sa_sequenceid = new sequenceid4 { Value = sequence },
                    sa_slotid = new slotid4 { Value = slot },
                    sa_highest_slotid = new slotid4 { Value = slot },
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
                opbind_conn_to_session = new BIND_CONN_TO_SESSION4args
                {
                    bctsa_sessid = new sessionid4 { Value = sessionId },
                    bctsa_dir = direction,
                    bctsa_use_conn_in_rdma_mode = false,
                },
            };
        }

        internal static nfs_argop4 ReclaimComplete(bool oneFs)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RECLAIM_COMPLETE, opreclaim_complete = new RECLAIM_COMPLETE4args { rca_one_fs = oneFs } };
        }

        internal static nfs_argop4 TestStateIds(params stateid4[] stateIds)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_TEST_STATEID, optest_stateid = new TEST_STATEID4args { ts_stateids = stateIds } };
        }

        internal static nfs_argop4 FreeStateId(stateid4 stateId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_FREE_STATEID, opfree_stateid = new FREE_STATEID4args { fsa_stateid = stateId } };
        }

        internal static nfs_argop4 Simple(nfs_opnum4 operation)
        {
            return new nfs_argop4 { argop = operation };
        }

        internal static nfs_argop4 PutRootFh()
        {
            return Simple(nfs_opnum4.OP_PUTROOTFH);
        }

        internal static nfs_argop4 GetFh()
        {
            return Simple(nfs_opnum4.OP_GETFH);
        }

        internal static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        internal static nfs_argop4 Lookup(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component(name) } };
        }

        internal static nfs_argop4 Remove(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_REMOVE, opremove = new REMOVE4args { target = Component(name) } };
        }

        internal static nfs_argop4 Rename(string oldName, string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RENAME, oprename = new RENAME4args { oldname = Component(oldName), newname = Component(newName) } };
        }

        internal static nfs_argop4 Link(string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LINK, oplink = new LINK4args { newname = Component(newName) } };
        }

        internal static nfs_argop4 CreateDirectory(string name)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE,
                opcreate = new CREATE4args
                {
                    objtype = new createtype4 { type = nfs_ftype4.NF4DIR },
                    objname = Component(name),
                    createattrs = EmptyAttributes(),
                },
            };
        }

        internal static nfs_argop4 CreateSymbolicLink(string name, string target)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE,
                opcreate = new CREATE4args
                {
                    objtype = new createtype4
                    {
                        type = nfs_ftype4.NF4LNK,
                        linkdata = new linktext4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(target) } } },
                    },
                    objname = Component(name),
                    createattrs = EmptyAttributes(),
                },
            };
        }

        internal static fattr4 EmptyAttributes()
        {
            return new fattr4 { attrmask = new bitmap4 { Value = Array.Empty<uint>() }, attr_vals = new attrlist4 { Value = Array.Empty<byte>() } };
        }

        internal static fattr4 SizeAttribute(ulong size)
        {
            byte[] value = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(value, size);
            return new fattr4 { attrmask = new bitmap4 { Value = new uint[] { 1u << 4 } }, attr_vals = new attrlist4 { Value = value } };
        }

        internal static fattr4 ModeAttribute(uint mode)
        {
            byte[] value = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(value, mode);
            return new fattr4 { attrmask = new bitmap4 { Value = new uint[] { 0, 1u << (33 - 32) } }, attr_vals = new attrlist4 { Value = value } };
        }

        internal static nfs_argop4 GetAttr(params uint[] words)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_GETATTR, opgetattr = new GETATTR4args { attr_request = new bitmap4 { Value = words } } };
        }

        internal static nfs_argop4 SetAttr(stateid4 stateId, fattr4 attributes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SETATTR, opsetattr = new SETATTR4args { stateid = stateId, obj_attributes = attributes } };
        }

        internal static nfs_argop4 Access(uint bits)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_ACCESS, opaccess = new ACCESS4args { access = bits } };
        }

        internal static nfs_argop4 SecInfo(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SECINFO, opsecinfo = new SECINFO4args { name = Component(name) } };
        }

        internal static nfs_argop4 SecInfoNoName(secinfo_style4 style)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SECINFO_NO_NAME, opsecinfo_no_name = new SECINFO_NO_NAME4args { Value = style } };
        }

        internal static nfs_argop4 ReadDirectory(ulong cookie, byte[] cookieVerifier, uint maximumCount, params uint[] words)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_READDIR,
                opreaddir = new READDIR4args
                {
                    cookie = new nfs_cookie4 { Value = cookie },
                    cookieverf = new verifier4 { Value = cookieVerifier },
                    dircount = new count4 { Value = maximumCount },
                    maxcount = new count4 { Value = maximumCount },
                    attr_request = new bitmap4 { Value = words },
                },
            };
        }

        internal static nfs_argop4 Open(string name, uint access, uint deny, byte[] owner, bool create, createmode4 mode, byte[]? verifier)
        {
            createhow4? how = null;
            if (create)
            {
                how = new createhow4 { mode = mode };
                switch (mode)
                {
                    case createmode4.EXCLUSIVE4:
                        how.createverf = new verifier4 { Value = verifier ?? new byte[8] };
                        break;
                    case createmode4.EXCLUSIVE4_1:
                        how.ch_createboth = new creatverfattr { cva_verf = new verifier4 { Value = verifier ?? new byte[8] }, cva_attrs = EmptyAttributes() };
                        break;
                    default:
                        how.createattrs = EmptyAttributes();
                        break;
                }
            }

            return OpenWith(
                access,
                deny,
                owner,
                new openflag4 { opentype = create ? opentype4.OPEN4_CREATE : opentype4.OPEN4_NOCREATE, how = how },
                new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Component(name) });
        }

        internal static nfs_argop4 OpenWith(uint access, uint deny, byte[] owner, openflag4 how, open_claim4 claim)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN,
                opopen = new OPEN4args
                {
                    seqid = new seqid4 { Value = 0 },
                    share_access = access,
                    share_deny = deny,
                    owner = new open_owner4 { Value = new state_owner4 { clientid = new clientid4 { Value = 0 }, owner = owner } },
                    openhow = how,
                    claim = claim,
                },
            };
        }

        internal static nfs_argop4 Close(stateid4 stateId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_CLOSE, opclose = new CLOSE4args { seqid = new seqid4 { Value = 0 }, open_stateid = stateId } };
        }

        internal static nfs_argop4 OpenDowngrade(stateid4 stateId, uint access, uint deny)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN_DOWNGRADE,
                opopen_downgrade = new OPEN_DOWNGRADE4args { open_stateid = stateId, seqid = new seqid4 { Value = 0 }, share_access = access, share_deny = deny },
            };
        }

        internal static nfs_argop4 Read(stateid4 stateId, ulong offset, uint count)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_READ, opread = new READ4args { stateid = stateId, offset = new offset4 { Value = offset }, count = new count4 { Value = count } } };
        }

        internal static nfs_argop4 Write(stateid4 stateId, ulong offset, byte[] data, stable_how4 stable)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_WRITE, opwrite = new WRITE4args { stateid = stateId, offset = new offset4 { Value = offset }, stable = stable, data = data } };
        }

        internal static nfs_argop4 Commit(ulong offset, uint count)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_COMMIT, opcommit = new COMMIT4args { offset = new offset4 { Value = offset }, count = new count4 { Value = count } } };
        }

        internal static nfs_argop4 LockNewOwner(nfs_lock_type4 type, ulong offset, ulong length, stateid4 openStateId, byte[] lockOwner)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCK,
                oplock = new LOCK4args
                {
                    locktype = type,
                    reclaim = false,
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                    locker = new locker4
                    {
                        new_lock_owner = true,
                        open_owner = new open_to_lock_owner4
                        {
                            open_seqid = new seqid4 { Value = 0 },
                            open_stateid = openStateId,
                            lock_seqid = new seqid4 { Value = 0 },
                            lock_owner = new lock_owner4 { Value = new state_owner4 { clientid = new clientid4 { Value = 0 }, owner = lockOwner } },
                        },
                    },
                },
            };
        }

        internal static nfs_argop4 LockExistingOwner(nfs_lock_type4 type, ulong offset, ulong length, stateid4 lockStateId)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCK,
                oplock = new LOCK4args
                {
                    locktype = type,
                    reclaim = false,
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                    locker = new locker4
                    {
                        new_lock_owner = false,
                        lock_owner = new exist_lock_owner4 { lock_stateid = lockStateId, lock_seqid = new seqid4 { Value = 0 } },
                    },
                },
            };
        }

        internal static nfs_argop4 LockTest(nfs_lock_type4 type, ulong offset, ulong length, ulong clientId, byte[] lockOwner)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKT,
                oplockt = new LOCKT4args
                {
                    locktype = type,
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                    owner = new lock_owner4 { Value = new state_owner4 { clientid = new clientid4 { Value = clientId }, owner = lockOwner } },
                },
            };
        }

        internal static nfs_argop4 Unlock(nfs_lock_type4 type, ulong offset, ulong length, stateid4 lockStateId)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKU,
                oplocku = new LOCKU4args
                {
                    locktype = type,
                    seqid = new seqid4 { Value = 0 },
                    lock_stateid = lockStateId,
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                },
            };
        }
    }
}
