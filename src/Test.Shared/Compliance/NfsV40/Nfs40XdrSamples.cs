namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Representative RFC 7531 values for the NFSv4.0 XDR round-trip cases: one argument per operation and, per operation,
    /// a successful result with every field filled plus an error result for each other arm of its result union.
    /// </summary>
    internal static class Nfs40XdrSamples
    {
        private static readonly byte[] Handle = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        internal static stateid4 State => new stateid4 { seqid = 3U, other = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 } };

        internal static change_info4 Change => new change_info4 { atomic = true, before = new changeid4 { Value = 10UL }, after = new changeid4 { Value = 11UL } };

        internal static fattr4 Attributes => Nfs40Ops.SizeAttribute(4096UL);

        internal static lock_owner4 Owner => Nfs40Ops.LockOwner(0x1122334455667788UL, "xdr-owner");

        internal static LOCK4denied Denied => new LOCK4denied { offset = new offset4 { Value = 5UL }, length = new length4 { Value = ulong.MaxValue }, locktype = nfs_lock_type4.WRITEW_LT, owner = Owner };

        internal static nfs_argop4 Argument(nfs_opnum4 operation)
        {
            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS: return Nfs40Ops.Access(0x3FU);
                case nfs_opnum4.OP_CLOSE: return Nfs40Ops.Close(State, 4U);
                case nfs_opnum4.OP_COMMIT: return Nfs40Ops.Commit(100UL, 200U);
                case nfs_opnum4.OP_CREATE: return Nfs40Ops.CreateSymlink("link", "target/path");
                case nfs_opnum4.OP_DELEGPURGE: return Nfs40Ops.DelegPurge(77UL);
                case nfs_opnum4.OP_DELEGRETURN: return Nfs40Ops.DelegReturn(State);
                case nfs_opnum4.OP_GETATTR: return Nfs40Ops.GetAttr(0, 1, 4, 33, 53);
                case nfs_opnum4.OP_GETFH: return Nfs40Ops.GetFh();
                case nfs_opnum4.OP_LINK: return Nfs40Ops.Link("hard");
                case nfs_opnum4.OP_LOCK: return Nfs40Ops.LockNew(nfs_lock_type4.READW_LT, 1UL, 2UL, State, 5U, 9UL, "owner", 0U, reclaim: true);
                case nfs_opnum4.OP_LOCKT: return Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, ulong.MaxValue, 9UL, "tester");
                case nfs_opnum4.OP_LOCKU: return Nfs40Ops.Unlock(nfs_lock_type4.READ_LT, 7UL, 8UL, State, 6U);
                case nfs_opnum4.OP_LOOKUP: return Nfs40Ops.Lookup("name\u00e9");
                case nfs_opnum4.OP_LOOKUPP: return Nfs40Ops.LookupP();
                case nfs_opnum4.OP_NVERIFY: return Nfs40Ops.NVerify(Attributes);
                case nfs_opnum4.OP_OPEN: return Nfs40Ops.OpenWith(9UL, "open-owner", 2U, 3U, 1U, new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.EXCLUSIVE4, createverf = new verifier4 { Value = Encoding.ASCII.GetBytes("12345678") } } }, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_CUR, delegate_cur_info = new open_claim_delegate_cur4 { delegate_stateid = State, file = Nfs40Ops.Name("file") } });
                case nfs_opnum4.OP_OPENATTR: return Nfs40Ops.OpenAttr(true);
                case nfs_opnum4.OP_OPEN_CONFIRM: return Nfs40Ops.OpenConfirm(State, 8U);
                case nfs_opnum4.OP_OPEN_DOWNGRADE: return Nfs40Ops.OpenDowngrade(State, 9U, 1U, 0U);
                case nfs_opnum4.OP_PUTFH: return Nfs40Ops.PutFh(Handle);
                case nfs_opnum4.OP_PUTPUBFH: return Nfs40Ops.PutPubFh();
                case nfs_opnum4.OP_PUTROOTFH: return Nfs40Ops.PutRootFh();
                case nfs_opnum4.OP_READ: return Nfs40Ops.Read(State, 4096UL, 8192U);
                case nfs_opnum4.OP_READDIR: return Nfs40Ops.ReadDir(3UL, Encoding.ASCII.GetBytes("cookieve"), 512U, 4096U, 1, 4);
                case nfs_opnum4.OP_READLINK: return Nfs40Ops.ReadLink();
                case nfs_opnum4.OP_REMOVE: return Nfs40Ops.Remove("gone");
                case nfs_opnum4.OP_RENAME: return Nfs40Ops.Rename("old", "new");
                case nfs_opnum4.OP_RENEW: return Nfs40Ops.Renew(42UL);
                case nfs_opnum4.OP_RESTOREFH: return Nfs40Ops.RestoreFh();
                case nfs_opnum4.OP_SAVEFH: return Nfs40Ops.SaveFh();
                case nfs_opnum4.OP_SECINFO: return Nfs40Ops.SecInfo("secure");
                case nfs_opnum4.OP_SETATTR: return Nfs40Ops.SetAttr(State, Attributes);
                case nfs_opnum4.OP_SETCLIENTID: return Nfs40Ops.SetClientId("xdr-client", Encoding.ASCII.GetBytes("abcdefgh"));
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM: return Nfs40Ops.SetClientIdConfirm(42UL, Encoding.ASCII.GetBytes("confirm!"));
                case nfs_opnum4.OP_VERIFY: return Nfs40Ops.Verify(Attributes);
                case nfs_opnum4.OP_WRITE: return Nfs40Ops.Write(State, 512UL, stable_how4.DATA_SYNC4, new byte[] { 1, 2, 3, 4, 5 });
                case nfs_opnum4.OP_RELEASE_LOCKOWNER: return Nfs40Ops.ReleaseLockOwner(9UL, "lock-owner");
                case nfs_opnum4.OP_ILLEGAL: return Nfs40Ops.Illegal();
                default: throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not an NFSv4.0 operation.");
            }
        }

        /// <summary>A successful result of the operation, then one result per other arm of its result union.</summary>
        internal static List<nfs_resop4> Results(nfs_opnum4 operation)
        {
            List<nfs_resop4> results = new List<nfs_resop4> { Success(operation) };
            nfs_resop4 failure = new nfs_resop4 { resop = operation };
            nfsstat4 error = nfsstat4.NFS4ERR_SERVERFAULT;
            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS: failure.opaccess = new ACCESS4res { status = error }; break;
                case nfs_opnum4.OP_CLOSE: failure.opclose = new CLOSE4res { status = error }; break;
                case nfs_opnum4.OP_COMMIT: failure.opcommit = new COMMIT4res { status = error }; break;
                case nfs_opnum4.OP_CREATE: failure.opcreate = new CREATE4res { status = error }; break;
                case nfs_opnum4.OP_DELEGPURGE: failure.opdelegpurge = new DELEGPURGE4res { status = nfsstat4.NFS4ERR_NOTSUPP }; break;
                case nfs_opnum4.OP_DELEGRETURN: failure.opdelegreturn = new DELEGRETURN4res { status = error }; break;
                case nfs_opnum4.OP_GETATTR: failure.opgetattr = new GETATTR4res { status = error }; break;
                case nfs_opnum4.OP_GETFH: failure.opgetfh = new GETFH4res { status = error }; break;
                case nfs_opnum4.OP_LINK: failure.oplink = new LINK4res { status = error }; break;
                case nfs_opnum4.OP_LOCK:
                    failure.oplock = new LOCK4res { status = nfsstat4.NFS4ERR_DENIED, denied = Denied };
                    results.Add(new nfs_resop4 { resop = operation, oplock = new LOCK4res { status = error } });
                    break;
                case nfs_opnum4.OP_LOCKT:
                    failure.oplockt = new LOCKT4res { status = nfsstat4.NFS4ERR_DENIED, denied = Denied };
                    results.Add(new nfs_resop4 { resop = operation, oplockt = new LOCKT4res { status = error } });
                    break;
                case nfs_opnum4.OP_LOCKU: failure.oplocku = new LOCKU4res { status = error }; break;
                case nfs_opnum4.OP_LOOKUP: failure.oplookup = new LOOKUP4res { status = nfsstat4.NFS4ERR_NOENT }; break;
                case nfs_opnum4.OP_LOOKUPP: failure.oplookupp = new LOOKUPP4res { status = nfsstat4.NFS4ERR_NOENT }; break;
                case nfs_opnum4.OP_NVERIFY: failure.opnverify = new NVERIFY4res { status = nfsstat4.NFS4ERR_SAME }; break;
                case nfs_opnum4.OP_OPEN: failure.opopen = new OPEN4res { status = error }; break;
                case nfs_opnum4.OP_OPENATTR: failure.opopenattr = new OPENATTR4res { status = nfsstat4.NFS4ERR_NOTSUPP }; break;
                case nfs_opnum4.OP_OPEN_CONFIRM: failure.opopen_confirm = new OPEN_CONFIRM4res { status = error }; break;
                case nfs_opnum4.OP_OPEN_DOWNGRADE: failure.opopen_downgrade = new OPEN_DOWNGRADE4res { status = error }; break;
                case nfs_opnum4.OP_PUTFH: failure.opputfh = new PUTFH4res { status = nfsstat4.NFS4ERR_BADHANDLE }; break;
                case nfs_opnum4.OP_PUTPUBFH: failure.opputpubfh = new PUTPUBFH4res { status = error }; break;
                case nfs_opnum4.OP_PUTROOTFH: failure.opputrootfh = new PUTROOTFH4res { status = error }; break;
                case nfs_opnum4.OP_READ: failure.opread = new READ4res { status = error }; break;
                case nfs_opnum4.OP_READDIR: failure.opreaddir = new READDIR4res { status = nfsstat4.NFS4ERR_BAD_COOKIE }; break;
                case nfs_opnum4.OP_READLINK: failure.opreadlink = new READLINK4res { status = error }; break;
                case nfs_opnum4.OP_REMOVE: failure.opremove = new REMOVE4res { status = error }; break;
                case nfs_opnum4.OP_RENAME: failure.oprename = new RENAME4res { status = error }; break;
                case nfs_opnum4.OP_RENEW: failure.oprenew = new RENEW4res { status = nfsstat4.NFS4ERR_STALE_CLIENTID }; break;
                case nfs_opnum4.OP_RESTOREFH: failure.oprestorefh = new RESTOREFH4res { status = nfsstat4.NFS4ERR_RESTOREFH }; break;
                case nfs_opnum4.OP_SAVEFH: failure.opsavefh = new SAVEFH4res { status = error }; break;
                case nfs_opnum4.OP_SECINFO: failure.opsecinfo = new SECINFO4res { status = error }; break;
                case nfs_opnum4.OP_SETATTR: failure.opsetattr = new SETATTR4res { status = nfsstat4.NFS4ERR_ATTRNOTSUPP, attrsset = new bitmap4 { Value = new uint[] { 0x10U } } }; break;
                case nfs_opnum4.OP_SETCLIENTID:
                    failure.opsetclientid = new SETCLIENTID4res { status = nfsstat4.NFS4ERR_CLID_INUSE, client_using = new clientaddr4 { r_netid = "tcp", r_addr = "192.0.2.1.8.1" } };
                    results.Add(new nfs_resop4 { resop = operation, opsetclientid = new SETCLIENTID4res { status = error } });
                    break;
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM: failure.opsetclientid_confirm = new SETCLIENTID_CONFIRM4res { status = nfsstat4.NFS4ERR_STALE_CLIENTID }; break;
                case nfs_opnum4.OP_VERIFY: failure.opverify = new VERIFY4res { status = nfsstat4.NFS4ERR_NOT_SAME }; break;
                case nfs_opnum4.OP_WRITE: failure.opwrite = new WRITE4res { status = error }; break;
                case nfs_opnum4.OP_RELEASE_LOCKOWNER: failure.oprelease_lockowner = new RELEASE_LOCKOWNER4res { status = nfsstat4.NFS4ERR_LOCKS_HELD }; break;
                case nfs_opnum4.OP_ILLEGAL: return results;
                default: throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not an NFSv4.0 operation.");
            }

            results.Add(failure);
            return results;
        }

        private static nfs_resop4 Success(nfs_opnum4 operation)
        {
            nfsstat4 ok = nfsstat4.NFS4_OK;
            nfs_resop4 result = new nfs_resop4 { resop = operation };
            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS: result.opaccess = new ACCESS4res { status = ok, resok4 = new ACCESS4resok { supported = 0x3FU, access = 0x1BU } }; break;
                case nfs_opnum4.OP_CLOSE: result.opclose = new CLOSE4res { status = ok, open_stateid = State }; break;
                case nfs_opnum4.OP_COMMIT: result.opcommit = new COMMIT4res { status = ok, resok4 = new COMMIT4resok { writeverf = new verifier4 { Value = Encoding.ASCII.GetBytes("writever") } } }; break;
                case nfs_opnum4.OP_CREATE: result.opcreate = new CREATE4res { status = ok, resok4 = new CREATE4resok { cinfo = Change, attrset = new bitmap4 { Value = new uint[] { 0U, 2U } } } }; break;
                case nfs_opnum4.OP_DELEGPURGE: result.opdelegpurge = new DELEGPURGE4res { status = ok }; break;
                case nfs_opnum4.OP_DELEGRETURN: result.opdelegreturn = new DELEGRETURN4res { status = ok }; break;
                case nfs_opnum4.OP_GETATTR: result.opgetattr = new GETATTR4res { status = ok, resok4 = new GETATTR4resok { obj_attributes = Attributes } }; break;
                case nfs_opnum4.OP_GETFH: result.opgetfh = new GETFH4res { status = ok, resok4 = new GETFH4resok { @object = new nfs_fh4 { Value = Handle } } }; break;
                case nfs_opnum4.OP_LINK: result.oplink = new LINK4res { status = ok, resok4 = new LINK4resok { cinfo = Change } }; break;
                case nfs_opnum4.OP_LOCK: result.oplock = new LOCK4res { status = ok, resok4 = new LOCK4resok { lock_stateid = State } }; break;
                case nfs_opnum4.OP_LOCKT: result.oplockt = new LOCKT4res { status = ok }; break;
                case nfs_opnum4.OP_LOCKU: result.oplocku = new LOCKU4res { status = ok, lock_stateid = State }; break;
                case nfs_opnum4.OP_LOOKUP: result.oplookup = new LOOKUP4res { status = ok }; break;
                case nfs_opnum4.OP_LOOKUPP: result.oplookupp = new LOOKUPP4res { status = ok }; break;
                case nfs_opnum4.OP_NVERIFY: result.opnverify = new NVERIFY4res { status = ok }; break;
                case nfs_opnum4.OP_OPEN:
                    result.opopen = new OPEN4res
                    {
                        status = ok,
                        resok4 = new OPEN4resok
                        {
                            stateid = State,
                            cinfo = Change,
                            rflags = 6U,
                            attrset = new bitmap4 { Value = new uint[] { 0x10U } },
                            delegation = new open_delegation4
                            {
                                delegation_type = open_delegation_type4.OPEN_DELEGATE_WRITE,
                                write = new open_write_delegation4
                                {
                                    stateid = State,
                                    recall = false,
                                    space_limit = new nfs_space_limit4 { limitby = limit_by4.NFS_LIMIT_SIZE, filesize = 1UL << 40 },
                                    permissions = new nfsace4 { type = new acetype4 { Value = 0U }, flag = new aceflag4 { Value = 0U }, access_mask = new acemask4 { Value = 0x1FFU }, who = new utf8str_mixed { Value = new utf8string { Value = Encoding.UTF8.GetBytes("OWNER@") } } },
                                },
                            },
                        },
                    };
                    break;
                case nfs_opnum4.OP_OPENATTR: result.opopenattr = new OPENATTR4res { status = ok }; break;
                case nfs_opnum4.OP_OPEN_CONFIRM: result.opopen_confirm = new OPEN_CONFIRM4res { status = ok, resok4 = new OPEN_CONFIRM4resok { open_stateid = State } }; break;
                case nfs_opnum4.OP_OPEN_DOWNGRADE: result.opopen_downgrade = new OPEN_DOWNGRADE4res { status = ok, resok4 = new OPEN_DOWNGRADE4resok { open_stateid = State } }; break;
                case nfs_opnum4.OP_PUTFH: result.opputfh = new PUTFH4res { status = ok }; break;
                case nfs_opnum4.OP_PUTPUBFH: result.opputpubfh = new PUTPUBFH4res { status = ok }; break;
                case nfs_opnum4.OP_PUTROOTFH: result.opputrootfh = new PUTROOTFH4res { status = ok }; break;
                case nfs_opnum4.OP_READ: result.opread = new READ4res { status = ok, resok4 = new READ4resok { eof = true, data = new byte[] { 9, 8, 7 } } }; break;
                case nfs_opnum4.OP_READDIR:
                    entry4 second = new entry4 { cookie = new nfs_cookie4 { Value = 4UL }, name = Nfs40Ops.Name("b"), attrs = Attributes };
                    entry4 first = new entry4 { cookie = new nfs_cookie4 { Value = 3UL }, name = Nfs40Ops.Name("a"), attrs = Attributes, nextentry = second };
                    result.opreaddir = new READDIR4res { status = ok, resok4 = new READDIR4resok { cookieverf = new verifier4 { Value = Encoding.ASCII.GetBytes("cookieve") }, reply = new dirlist4 { entries = first, eof = true } } };
                    break;
                case nfs_opnum4.OP_READLINK: result.opreadlink = new READLINK4res { status = ok, resok4 = new READLINK4resok { link = new linktext4 { Value = Encoding.UTF8.GetBytes("target") } } }; break;
                case nfs_opnum4.OP_REMOVE: result.opremove = new REMOVE4res { status = ok, resok4 = new REMOVE4resok { cinfo = Change } }; break;
                case nfs_opnum4.OP_RENAME: result.oprename = new RENAME4res { status = ok, resok4 = new RENAME4resok { source_cinfo = Change, target_cinfo = Change } }; break;
                case nfs_opnum4.OP_RENEW: result.oprenew = new RENEW4res { status = ok }; break;
                case nfs_opnum4.OP_RESTOREFH: result.oprestorefh = new RESTOREFH4res { status = ok }; break;
                case nfs_opnum4.OP_SAVEFH: result.opsavefh = new SAVEFH4res { status = ok }; break;
                case nfs_opnum4.OP_SECINFO:
                    result.opsecinfo = new SECINFO4res
                    {
                        status = ok,
                        resok4 = new SECINFO4resok
                        {
                            Value = new secinfo4[]
                            {
                                new secinfo4 { flavor = 6U, flavor_info = new rpcsec_gss_info { oid = new sec_oid4 { Value = new byte[] { 0x2A, 0x86, 0x48 } }, qop = new qop4 { Value = 0U }, service = rpc_gss_svc_t.RPC_GSS_SVC_INTEGRITY } },
                                new secinfo4 { flavor = 1U },
                            },
                        },
                    };
                    break;
                case nfs_opnum4.OP_SETATTR: result.opsetattr = new SETATTR4res { status = ok, attrsset = new bitmap4 { Value = new uint[] { 0x10U } } }; break;
                case nfs_opnum4.OP_SETCLIENTID: result.opsetclientid = new SETCLIENTID4res { status = ok, resok4 = new SETCLIENTID4resok { clientid = new clientid4 { Value = 42UL }, setclientid_confirm = new verifier4 { Value = Encoding.ASCII.GetBytes("confirm!") } } }; break;
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM: result.opsetclientid_confirm = new SETCLIENTID_CONFIRM4res { status = ok }; break;
                case nfs_opnum4.OP_VERIFY: result.opverify = new VERIFY4res { status = ok }; break;
                case nfs_opnum4.OP_WRITE: result.opwrite = new WRITE4res { status = ok, resok4 = new WRITE4resok { count = new count4 { Value = 5U }, committed = stable_how4.FILE_SYNC4, writeverf = new verifier4 { Value = Encoding.ASCII.GetBytes("writever") } } }; break;
                case nfs_opnum4.OP_RELEASE_LOCKOWNER: result.oprelease_lockowner = new RELEASE_LOCKOWNER4res { status = ok }; break;
                case nfs_opnum4.OP_ILLEGAL: result.opillegal = new ILLEGAL4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL }; break;
                default: throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not an NFSv4.0 operation.");
            }

            return result;
        }
    }
}
