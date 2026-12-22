namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Builders for NFSv4.0 COMPOUND arguments (RFC 7531 types) used by the compliance cases, and a status reader that
    /// works for every result type (each result starts with its nfsstat4).
    /// </summary>
    internal static class Nfs40Ops
    {
        /// <summary>Share access READ.</summary>
        internal const uint AccessRead = 1U;

        /// <summary>Share access WRITE.</summary>
        internal const uint AccessWrite = 2U;

        /// <summary>Share access BOTH.</summary>
        internal const uint AccessBoth = 3U;

        /// <summary>Share deny NONE.</summary>
        internal const uint DenyNone = 0U;

        /// <summary>Share deny WRITE.</summary>
        internal const uint DenyWrite = 2U;

        /// <summary>Share deny BOTH.</summary>
        internal const uint DenyBoth = 3U;

        /// <summary>Gets the anonymous special stateid (all zeros, RFC 7530 9.1.4.3).</summary>
        internal static stateid4 AnonymousStateId => new stateid4 { seqid = 0U, other = new byte[12] };

        /// <summary>Gets the READ bypass special stateid (all ones, RFC 7530 9.1.4.3).</summary>
        internal static stateid4 BypassStateId => new stateid4 { seqid = uint.MaxValue, other = new byte[] { 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255 } };

        internal static nfsstat4 StatusOf(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            XdrReader reader = new XdrReader(writer.ToArray());
            _ = reader.ReadUInt32();
            return (nfsstat4)reader.ReadUInt32();
        }

        internal static component4 Name(string name)
        {
            return NameBytes(Encoding.UTF8.GetBytes(name));
        }

        internal static component4 NameBytes(byte[] name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = name } } };
        }

        internal static bitmap4 Bitmap(params int[] attributes)
        {
            uint[] words = new uint[3];
            int used = 0;
            for (int index = 0; index < attributes.Length; index++)
            {
                int word = attributes[index] / 32;
                words[word] |= 1U << (attributes[index] % 32);
                used = Math.Max(used, word + 1);
            }

            uint[] value = new uint[used];
            Array.Copy(words, value, used);
            return new bitmap4 { Value = value };
        }

        internal static nfs_argop4 PutRootFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH };
        }

        internal static nfs_argop4 PutPubFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTPUBFH };
        }

        internal static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        internal static nfs_argop4 GetFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_GETFH };
        }

        internal static nfs_argop4 SaveFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SAVEFH };
        }

        internal static nfs_argop4 RestoreFh()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RESTOREFH };
        }

        internal static nfs_argop4 LookupP()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUPP };
        }

        internal static nfs_argop4 ReadLink()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_READLINK };
        }

        internal static nfs_argop4 Lookup(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Name(name) } };
        }

        internal static nfs_argop4 LookupBytes(byte[] name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = NameBytes(name) } };
        }

        /// <summary>PUTROOTFH and LOOKUP of each component of a path such as <c>rw/dir/file</c>.</summary>
        internal static List<nfs_argop4> Path(string path)
        {
            List<nfs_argop4> operations = new List<nfs_argop4> { PutRootFh() };
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index < parts.Length; index++)
            {
                operations.Add(Lookup(parts[index]));
            }

            return operations;
        }

        internal static nfs_argop4 GetAttr(params int[] attributes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_GETATTR, opgetattr = new GETATTR4args { attr_request = Bitmap(attributes) } };
        }

        internal static nfs_argop4 GetAttrBitmap(bitmap4 bitmap)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_GETATTR, opgetattr = new GETATTR4args { attr_request = bitmap } };
        }

        internal static nfs_argop4 Access(uint mask)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_ACCESS, opaccess = new ACCESS4args { access = mask } };
        }

        internal static nfs_argop4 CreateDirectory(string name)
        {
            return Create(nfs_ftype4.NF4DIR, name, null);
        }

        internal static nfs_argop4 CreateSymlink(string name, string target)
        {
            return Create(nfs_ftype4.NF4LNK, name, target);
        }

        internal static nfs_argop4 Create(nfs_ftype4 type, string name, string? linkTarget)
        {
            createtype4 objectType = new createtype4 { type = type };
            if (type == nfs_ftype4.NF4LNK)
            {
                objectType.linkdata = new linktext4 { Value = Encoding.UTF8.GetBytes(linkTarget ?? string.Empty) };
            }
            else if (type == nfs_ftype4.NF4BLK || type == nfs_ftype4.NF4CHR)
            {
                objectType.devdata = new specdata4 { specdata1 = 1U, specdata2 = 2U };
            }

            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE,
                opcreate = new CREATE4args { objtype = objectType, objname = Name(name), createattrs = EmptyAttributes() },
            };
        }

        internal static fattr4 EmptyAttributes()
        {
            return new fattr4 { attrmask = new bitmap4 { Value = Array.Empty<uint>() }, attr_vals = new attrlist4 { Value = Array.Empty<byte>() } };
        }

        internal static fattr4 Attributes(bitmap4 mask, byte[] values)
        {
            return new fattr4 { attrmask = mask, attr_vals = new attrlist4 { Value = values } };
        }

        /// <summary>An fattr4 holding only <c>size</c> (attribute 4).</summary>
        internal static fattr4 SizeAttribute(ulong size)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt64(size);
            return Attributes(Bitmap((int)Nfs40Constants.FATTR4_SIZE), writer.ToArray());
        }

        /// <summary>An fattr4 holding only <c>mode</c> (attribute 33).</summary>
        internal static fattr4 ModeAttribute(uint mode)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(mode);
            return Attributes(Bitmap((int)Nfs40Constants.FATTR4_MODE), writer.ToArray());
        }

        /// <summary>An fattr4 holding only <c>type</c> (attribute 1).</summary>
        internal static fattr4 TypeAttribute(nfs_ftype4 type)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32((uint)type);
            return Attributes(Bitmap((int)Nfs40Constants.FATTR4_TYPE), writer.ToArray());
        }

        internal static nfs_argop4 Remove(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_REMOVE, opremove = new REMOVE4args { target = Name(name) } };
        }

        internal static nfs_argop4 Rename(string oldName, string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RENAME, oprename = new RENAME4args { oldname = Name(oldName), newname = Name(newName) } };
        }

        internal static nfs_argop4 Link(string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LINK, oplink = new LINK4args { newname = Name(newName) } };
        }

        internal static nfs_argop4 Read(stateid4 stateId, ulong offset, uint count)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_READ, opread = new READ4args { stateid = stateId, offset = new offset4 { Value = offset }, count = new count4 { Value = count } } };
        }

        internal static nfs_argop4 Write(stateid4 stateId, ulong offset, stable_how4 stable, byte[] data)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_WRITE, opwrite = new WRITE4args { stateid = stateId, offset = new offset4 { Value = offset }, stable = stable, data = data } };
        }

        internal static nfs_argop4 Commit(ulong offset, uint count)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_COMMIT, opcommit = new COMMIT4args { offset = new offset4 { Value = offset }, count = new count4 { Value = count } } };
        }

        internal static nfs_argop4 ReadDir(ulong cookie, byte[] verifier, uint dirCount, uint maxCount, params int[] attributes)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_READDIR,
                opreaddir = new READDIR4args
                {
                    cookie = new nfs_cookie4 { Value = cookie },
                    cookieverf = new verifier4 { Value = verifier },
                    dircount = new count4 { Value = dirCount },
                    maxcount = new count4 { Value = maxCount },
                    attr_request = Bitmap(attributes),
                },
            };
        }

        internal static nfs_argop4 SetAttr(stateid4 stateId, fattr4 attributes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SETATTR, opsetattr = new SETATTR4args { stateid = stateId, obj_attributes = attributes } };
        }

        internal static nfs_argop4 Verify(fattr4 attributes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_VERIFY, opverify = new VERIFY4args { obj_attributes = attributes } };
        }

        internal static nfs_argop4 NVerify(fattr4 attributes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_NVERIFY, opnverify = new NVERIFY4args { obj_attributes = attributes } };
        }

        internal static nfs_argop4 SecInfo(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_SECINFO, opsecinfo = new SECINFO4args { name = Name(name) } };
        }

        internal static nfs_argop4 SetClientId(string identity, byte[] verifier)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SETCLIENTID,
                opsetclientid = new SETCLIENTID4args
                {
                    client = new nfs_client_id4 { verifier = new verifier4 { Value = verifier }, id = Encoding.UTF8.GetBytes(identity) },
                    callback = new cb_client4 { cb_program = 0U, cb_location = new clientaddr4 { r_netid = "tcp", r_addr = "127.0.0.1.0.0" } },
                    callback_ident = 1U,
                },
            };
        }

        internal static nfs_argop4 SetClientIdConfirm(ulong clientId, byte[] confirm)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                opsetclientid_confirm = new SETCLIENTID_CONFIRM4args { clientid = new clientid4 { Value = clientId }, setclientid_confirm = new verifier4 { Value = confirm } },
            };
        }

        internal static nfs_argop4 Renew(ulong clientId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RENEW, oprenew = new RENEW4args { clientid = new clientid4 { Value = clientId } } };
        }

        internal static open_owner4 OpenOwner(ulong clientId, string owner)
        {
            return new open_owner4 { clientid = new clientid4 { Value = clientId }, owner = Encoding.UTF8.GetBytes(owner) };
        }

        internal static lock_owner4 LockOwner(ulong clientId, string owner)
        {
            return new lock_owner4 { clientid = new clientid4 { Value = clientId }, owner = Encoding.UTF8.GetBytes(owner) };
        }

        /// <summary>OPEN with CLAIM_NULL; <paramref name="create"/> selects OPEN4_CREATE UNCHECKED4 with no attributes.</summary>
        internal static nfs_argop4 Open(ulong clientId, string owner, uint seqid, uint access, uint deny, string name, bool create)
        {
            openflag4 how = create
                ? new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.UNCHECKED4, createattrs = EmptyAttributes() } }
                : new openflag4 { opentype = opentype4.OPEN4_NOCREATE };
            return OpenWith(clientId, owner, seqid, access, deny, how, new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Name(name) });
        }

        internal static nfs_argop4 OpenWith(ulong clientId, string owner, uint seqid, uint access, uint deny, openflag4 how, open_claim4 claim)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN,
                opopen = new OPEN4args
                {
                    seqid = new seqid4 { Value = seqid },
                    share_access = access,
                    share_deny = deny,
                    owner = OpenOwner(clientId, owner),
                    openhow = how,
                    claim = claim,
                },
            };
        }

        internal static nfs_argop4 OpenConfirm(stateid4 stateId, uint seqid)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_OPEN_CONFIRM, opopen_confirm = new OPEN_CONFIRM4args { open_stateid = stateId, seqid = new seqid4 { Value = seqid } } };
        }

        internal static nfs_argop4 OpenDowngrade(stateid4 stateId, uint seqid, uint access, uint deny)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN_DOWNGRADE,
                opopen_downgrade = new OPEN_DOWNGRADE4args { open_stateid = stateId, seqid = new seqid4 { Value = seqid }, share_access = access, share_deny = deny },
            };
        }

        internal static nfs_argop4 Close(stateid4 stateId, uint seqid)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_CLOSE, opclose = new CLOSE4args { open_stateid = stateId, seqid = new seqid4 { Value = seqid } } };
        }

        internal static nfs_argop4 LockNew(nfs_lock_type4 type, ulong offset, ulong length, stateid4 openStateId, uint openSeqid, ulong clientId, string lockOwner, uint lockSeqid, bool reclaim = false)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCK,
                oplock = new LOCK4args
                {
                    locktype = type,
                    reclaim = reclaim,
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                    locker = new locker4
                    {
                        new_lock_owner = true,
                        open_owner = new open_to_lock_owner4
                        {
                            open_seqid = new seqid4 { Value = openSeqid },
                            open_stateid = openStateId,
                            lock_seqid = new seqid4 { Value = lockSeqid },
                            lock_owner = LockOwner(clientId, lockOwner),
                        },
                    },
                },
            };
        }

        internal static nfs_argop4 LockExisting(nfs_lock_type4 type, ulong offset, ulong length, stateid4 lockStateId, uint lockSeqid)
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
                        lock_owner = new exist_lock_owner4 { lock_stateid = lockStateId, lock_seqid = new seqid4 { Value = lockSeqid } },
                    },
                },
            };
        }

        internal static nfs_argop4 LockTest(nfs_lock_type4 type, ulong offset, ulong length, ulong clientId, string lockOwner)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKT,
                oplockt = new LOCKT4args { locktype = type, offset = new offset4 { Value = offset }, length = new length4 { Value = length }, owner = LockOwner(clientId, lockOwner) },
            };
        }

        internal static nfs_argop4 Unlock(nfs_lock_type4 type, ulong offset, ulong length, stateid4 lockStateId, uint seqid)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKU,
                oplocku = new LOCKU4args { locktype = type, seqid = new seqid4 { Value = seqid }, lock_stateid = lockStateId, offset = new offset4 { Value = offset }, length = new length4 { Value = length } },
            };
        }

        internal static nfs_argop4 ReleaseLockOwner(ulong clientId, string lockOwner)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RELEASE_LOCKOWNER, oprelease_lockowner = new RELEASE_LOCKOWNER4args { lock_owner = LockOwner(clientId, lockOwner) } };
        }

        internal static nfs_argop4 DelegReturn(stateid4 stateId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DELEGRETURN, opdelegreturn = new DELEGRETURN4args { deleg_stateid = stateId } };
        }

        internal static nfs_argop4 DelegPurge(ulong clientId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DELEGPURGE, opdelegpurge = new DELEGPURGE4args { clientid = new clientid4 { Value = clientId } } };
        }

        internal static nfs_argop4 OpenAttr(bool createDirectory)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_OPENATTR, opopenattr = new OPENATTR4args { createdir = createDirectory } };
        }

        internal static nfs_argop4 Illegal()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_ILLEGAL };
        }

        internal static stateid4 WithSeqid(stateid4 stateId, uint seqid)
        {
            return new stateid4 { seqid = seqid, other = (byte[])(stateId.other ?? new byte[12]).Clone() };
        }

        internal static stateid4 WithOther(stateid4 stateId, byte[] other)
        {
            return new stateid4 { seqid = stateId.seqid, other = other };
        }
    }
}
