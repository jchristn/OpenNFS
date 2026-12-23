namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// The probe tables: one request per REQUIRED operation (RFC 7862 Table 5, with the status the specification gives
    /// for that request), positive and negative requests for the OPTIONAL and RECOMMENDED operations carried over from
    /// NFSv4.1 that the server implements (RFC 8881 Section 18), and one request per operation it declines (OPTIONAL,
    /// RECOMMENDED or MNI, which must be NFS4ERR_NOTSUPP, RFC 7862 Section 13). Files used: <c>file</c> (content
    /// <c>compliance</c>), directory <c>dir</c>, and the expendable files <c>victim</c> and <c>rename-me</c>.
    /// </summary>
    internal static class Nfs42ComplianceProbes
    {
        private const uint WriteLock = 2U;
        private const uint ShareAccessRead = 1U;
        private const uint TypeAttributeWord = 1U << 1;
        private const uint FilesLayout = 1U;

        /// <summary>Creates the probes of the REQUIRED operations (RFC 7862 Table 5) other than the session operations.</summary>
        /// <returns>The probes, RECLAIM_COMPLETE first (it must precede OPEN and LOCK, RFC 8881 18.51.3).</returns>
        internal static IReadOnlyList<Nfs42ComplianceProbe> CreateRequired()
        {
            return new List<Nfs42ComplianceProbe>
            {
                new Nfs42ComplianceProbe("RECLAIM_COMPLETE", nfs_opnum4.OP_RECLAIM_COMPLETE, "RFC 8881 18.51.3", c => Ops(Op(nfs_opnum4.OP_RECLAIM_COMPLETE, w => w.WriteBoolean(false))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("ACCESS", nfs_opnum4.OP_ACCESS, "RFC 8881 18.1.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_ACCESS, w => w.WriteUInt32(0x1FU))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("CLOSE", nfs_opnum4.OP_CLOSE, "RFC 8881 8.2.4, 18.2.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_CLOSE, w => { w.WriteUInt32(0U); Nfs42ComplianceXdr.BogusStateId(w); })), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("COMMIT", nfs_opnum4.OP_COMMIT, "RFC 8881 18.3.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_COMMIT, w => { w.WriteUInt64(0UL); w.WriteUInt32(0U); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("CREATE", nfs_opnum4.OP_CREATE, "RFC 8881 18.4.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_CREATE, w => { w.WriteUInt32((uint)nfs_ftype4.NF4DIR); Nfs42ComplianceXdr.Text(w, "created-dir"); Nfs42ComplianceXdr.EmptyAttributes(w); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("GETATTR", nfs_opnum4.OP_GETATTR, "RFC 8881 18.7.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_GETATTR, w => Nfs42ComplianceXdr.Bitmap(w, TypeAttributeWord))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("GETFH", nfs_opnum4.OP_GETFH, "RFC 8881 18.8.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_GETFH, null)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("LOCK", nfs_opnum4.OP_LOCK, "RFC 8881 8.2.4, 18.10.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_LOCK, w =>
                {
                    w.WriteUInt32(WriteLock);
                    w.WriteBoolean(false);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(1UL);
                    w.WriteBoolean(true);
                    w.WriteUInt32(0U);
                    Nfs42ComplianceXdr.BogusStateId(w);
                    w.WriteUInt32(0U);
                    Nfs42ComplianceXdr.LockOwner(w, c.ClientId, "lock-owner");
                })), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("LOCKT", nfs_opnum4.OP_LOCKT, "RFC 8881 18.11.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_LOCKT, w => { w.WriteUInt32(WriteLock); w.WriteUInt64(0UL); w.WriteUInt64(1UL); Nfs42ComplianceXdr.LockOwner(w, c.ClientId, "lock-owner"); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("LOCKU", nfs_opnum4.OP_LOCKU, "RFC 8881 8.2.4, 18.12.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_LOCKU, w => { w.WriteUInt32(WriteLock); w.WriteUInt32(0U); Nfs42ComplianceXdr.BogusStateId(w); w.WriteUInt64(0UL); w.WriteUInt64(1UL); })), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("LOOKUPP", nfs_opnum4.OP_LOOKUPP, "RFC 8881 18.14.3", c => On(c.DirectoryHandle, Op(nfs_opnum4.OP_LOOKUPP, null)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("NVERIFY", nfs_opnum4.OP_NVERIFY, "RFC 8881 18.15.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_NVERIFY, Nfs42ComplianceXdr.EmptyAttributes)), nfsstat4.NFS4ERR_SAME),
                new Nfs42ComplianceProbe("OPEN", nfs_opnum4.OP_OPEN, "RFC 8881 8.4.2.1, 18.16.3, 18.51.3", c => AfterReclaimComplete(c.RootHandle, Op(nfs_opnum4.OP_OPEN, w =>
                {
                    w.WriteUInt32(0U);
                    w.WriteUInt32(ShareAccessRead);
                    w.WriteUInt32(0U);
                    Nfs42ComplianceXdr.LockOwner(w, c.ClientId, "open-owner");
                    w.WriteUInt32((uint)opentype4.OPEN4_NOCREATE);
                    w.WriteUInt32((uint)open_claim_type4.CLAIM_NULL);
                    Nfs42ComplianceXdr.Text(w, "file");
                })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("OPEN_DOWNGRADE", nfs_opnum4.OP_OPEN_DOWNGRADE, "RFC 8881 8.2.4, 18.18.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_OPEN_DOWNGRADE, w => { Nfs42ComplianceXdr.BogusStateId(w); w.WriteUInt32(0U); w.WriteUInt32(ShareAccessRead); w.WriteUInt32(0U); })), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("PUTPUBFH", nfs_opnum4.OP_PUTPUBFH, "RFC 8881 18.20.3", c => Ops(Op(nfs_opnum4.OP_PUTPUBFH, null)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("READ", nfs_opnum4.OP_READ, "RFC 8881 8.2.3, 18.22.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_READ, w => { Nfs42ComplianceXdr.AnonymousStateId(w); w.WriteUInt64(0UL); w.WriteUInt32(4U); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("READDIR", nfs_opnum4.OP_READDIR, "RFC 8881 18.23.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_READDIR, w => { w.WriteUInt64(0UL); w.WriteFixedOpaque(new byte[8]); w.WriteUInt32(4096U); w.WriteUInt32(8192U); Nfs42ComplianceXdr.Bitmap(w); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("REMOVE", nfs_opnum4.OP_REMOVE, "RFC 8881 18.25.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_REMOVE, w => Nfs42ComplianceXdr.Text(w, "victim"))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("RENAME", nfs_opnum4.OP_RENAME, "RFC 8881 18.26.3", c => Ops(Encode(Nfs42ComplianceOps.PutFh(c.RootHandle)), Encode(Nfs42ComplianceOps.SaveFh()), Encode(Nfs42ComplianceOps.PutFh(c.RootHandle)), Op(nfs_opnum4.OP_RENAME, w => { Nfs42ComplianceXdr.Text(w, "rename-me"); Nfs42ComplianceXdr.Text(w, "renamed"); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("RESTOREFH", nfs_opnum4.OP_RESTOREFH, "RFC 8881 18.27.3", c => Ops(Encode(Nfs42ComplianceOps.PutFh(c.RootHandle)), Encode(Nfs42ComplianceOps.SaveFh()), Op(nfs_opnum4.OP_RESTOREFH, null)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("SECINFO", nfs_opnum4.OP_SECINFO, "RFC 8881 18.29.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_SECINFO, w => Nfs42ComplianceXdr.Text(w, "file"))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("SETATTR", nfs_opnum4.OP_SETATTR, "RFC 8881 18.30.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_SETATTR, w => { Nfs42ComplianceXdr.AnonymousStateId(w); Nfs42ComplianceXdr.EmptyAttributes(w); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("VERIFY", nfs_opnum4.OP_VERIFY, "RFC 8881 18.31.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_VERIFY, Nfs42ComplianceXdr.EmptyAttributes)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("WRITE", nfs_opnum4.OP_WRITE, "RFC 8881 8.2.3, 18.32.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_WRITE, w => { Nfs42ComplianceXdr.AnonymousStateId(w); w.WriteUInt64(0UL); w.WriteUInt32((uint)stable_how4.UNSTABLE4); w.WriteVariableOpaque(new byte[] { 0x43 }); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("BACKCHANNEL_CTL", nfs_opnum4.OP_BACKCHANNEL_CTL, "RFC 8881 18.33.3", c => Ops(Op(nfs_opnum4.OP_BACKCHANNEL_CTL, w => { w.WriteUInt32(0x40000000U); w.WriteUInt32(1U); w.WriteUInt32(0U); })), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("FREE_STATEID", nfs_opnum4.OP_FREE_STATEID, "RFC 8881 18.38.3", c => Ops(Op(nfs_opnum4.OP_FREE_STATEID, Nfs42ComplianceXdr.BogusStateId)), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("SET_SSV", nfs_opnum4.OP_SET_SSV, "RFC 8881 18.47.3", c => Ops(Op(nfs_opnum4.OP_SET_SSV, w => { w.WriteVariableOpaque(new byte[16]); w.WriteVariableOpaque(new byte[16]); })), nfsstat4.NFS4ERR_INVAL),
                new Nfs42ComplianceProbe("TEST_STATEID", nfs_opnum4.OP_TEST_STATEID, "RFC 8881 18.48.3", c => Ops(Op(nfs_opnum4.OP_TEST_STATEID, w => { w.WriteUInt32(1U); Nfs42ComplianceXdr.BogusStateId(w); })), nfsstat4.NFS4_OK),
            };
        }

        /// <summary>
        /// Creates the positive and negative probes of the OPTIONAL and RECOMMENDED NFSv4.1 operations the server
        /// implements on NFSv4.2: DELEGRETURN, LINK, READLINK and SECINFO_NO_NAME (RFC 7862 Table 5, RFC 8881 Section 18).
        /// </summary>
        /// <returns>The probes.</returns>
        internal static IReadOnlyList<Nfs42ComplianceProbe> CreateImplemented()
        {
            return new List<Nfs42ComplianceProbe>
            {
                new Nfs42ComplianceProbe("DELEGRETURN", "BadStateId", "DELEGRETURN of a stateid that is not a delegation gets NFS4ERR_BAD_STATEID; the server grants no delegations", nfs_opnum4.OP_DELEGRETURN, "RFC 8881 10.2, 18.6.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_DELEGRETURN, Nfs42ComplianceXdr.BogusStateId)), nfsstat4.NFS4ERR_BAD_STATEID),
                new Nfs42ComplianceProbe("LINK", "Created", "LINK of the saved file into the current directory gets NFS4_OK", nfs_opnum4.OP_LINK, "RFC 8881 18.9.3", c => Link(c.FileHandle, c.RootHandle, "hard-link"), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("LINK", "Exists", "LINK onto a name that exists in the target directory gets NFS4ERR_EXIST", nfs_opnum4.OP_LINK, "RFC 8881 18.9.3", c => Link(c.FileHandle, c.RootHandle, "victim"), nfsstat4.NFS4ERR_EXIST),
                new Nfs42ComplianceProbe("LINK", "SourceIsDirectory", "LINK whose saved filehandle is a directory gets NFS4ERR_ISDIR", nfs_opnum4.OP_LINK, "RFC 8881 18.9.3", c => Link(c.DirectoryHandle, c.RootHandle, "dir-link"), nfsstat4.NFS4ERR_ISDIR),
                new Nfs42ComplianceProbe("LINK", "TargetNotDirectory", "LINK whose current filehandle is not a directory gets NFS4ERR_NOTDIR", nfs_opnum4.OP_LINK, "RFC 8881 18.9.3", c => Link(c.FileHandle, c.FileHandle, "link"), nfsstat4.NFS4ERR_NOTDIR),
                new Nfs42ComplianceProbe("READLINK", "Symlink", "READLINK of a symbolic link made by CREATE NF4LNK gets NFS4_OK", nfs_opnum4.OP_READLINK, "RFC 8881 18.4.3, 18.24.3", c => Ops(
                    Encode(Nfs42ComplianceOps.PutFh(c.RootHandle)),
                    Op(nfs_opnum4.OP_CREATE, w => { w.WriteUInt32((uint)nfs_ftype4.NF4LNK); Nfs42ComplianceXdr.Text(w, "target/path.txt"); Nfs42ComplianceXdr.Text(w, "symlink"); Nfs42ComplianceXdr.EmptyAttributes(w); }),
                    Op(nfs_opnum4.OP_READLINK, null)), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("READLINK", "RegularFile", "READLINK of a regular file gets NFS4ERR_INVAL or NFS4ERR_WRONG_TYPE", nfs_opnum4.OP_READLINK, "RFC 8881 15.1.2.9, 18.24.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_READLINK, null)), nfsstat4.NFS4ERR_INVAL, nfsstat4.NFS4ERR_WRONG_TYPE),
                new Nfs42ComplianceProbe("SECINFO_NO_NAME", "CurrentFh", "SECINFO_NO_NAME with SECINFO_STYLE4_CURRENT_FH on the root gets NFS4_OK", nfs_opnum4.OP_SECINFO_NO_NAME, "RFC 8881 18.45.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_SECINFO_NO_NAME, w => w.WriteUInt32((uint)secinfo_style4.SECINFO_STYLE4_CURRENT_FH))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("SECINFO_NO_NAME", "Parent", "SECINFO_NO_NAME with SECINFO_STYLE4_PARENT on a directory below the root gets NFS4_OK", nfs_opnum4.OP_SECINFO_NO_NAME, "RFC 8881 18.45.3", c => On(c.DirectoryHandle, Op(nfs_opnum4.OP_SECINFO_NO_NAME, w => w.WriteUInt32((uint)secinfo_style4.SECINFO_STYLE4_PARENT))), nfsstat4.NFS4_OK),
                new Nfs42ComplianceProbe("SECINFO_NO_NAME", "ParentOfRoot", "SECINFO_NO_NAME with SECINFO_STYLE4_PARENT at the root gets NFS4ERR_NOENT", nfs_opnum4.OP_SECINFO_NO_NAME, "RFC 8881 18.45.3", c => On(c.RootHandle, Op(nfs_opnum4.OP_SECINFO_NO_NAME, w => w.WriteUInt32((uint)secinfo_style4.SECINFO_STYLE4_PARENT))), nfsstat4.NFS4ERR_NOENT),
                new Nfs42ComplianceProbe("SECINFO_NO_NAME", "ParentOfFile", "SECINFO_NO_NAME with SECINFO_STYLE4_PARENT on a regular file gets NFS4ERR_NOTDIR", nfs_opnum4.OP_SECINFO_NO_NAME, "RFC 8881 18.45.3", c => On(c.FileHandle, Op(nfs_opnum4.OP_SECINFO_NO_NAME, w => w.WriteUInt32((uint)secinfo_style4.SECINFO_STYLE4_PARENT))), nfsstat4.NFS4ERR_NOTDIR),
            };
        }

        /// <summary>Creates the probes of the operations the NFSv4.2 listener declines with NFS4ERR_NOTSUPP.</summary>
        /// <returns>The probes.</returns>
        internal static IReadOnlyList<Nfs42ComplianceProbe> CreateDeclined()
        {
            const string Optional = "RFC 7862 13 (OPTIONAL: NFS4ERR_NOTSUPP when not implemented)";
            const string MustNot = "RFC 7862 13 (MNI), RFC 8881 15.2";
            return new List<Nfs42ComplianceProbe>
            {
                new Nfs42ComplianceProbe("DELEGPURGE", nfs_opnum4.OP_DELEGPURGE, Optional, c => Ops(Op(nfs_opnum4.OP_DELEGPURGE, w => w.WriteUInt64(c.ClientId))), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("OPENATTR", nfs_opnum4.OP_OPENATTR, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_OPENATTR, w => w.WriteBoolean(false))), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("OPEN_CONFIRM", nfs_opnum4.OP_OPEN_CONFIRM, MustNot, c => On(c.FileHandle, Op(nfs_opnum4.OP_OPEN_CONFIRM, w => { Nfs42ComplianceXdr.BogusStateId(w); w.WriteUInt32(1U); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("RENEW", nfs_opnum4.OP_RENEW, MustNot, c => Ops(Op(nfs_opnum4.OP_RENEW, w => w.WriteUInt64(c.ClientId))), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("SETCLIENTID", nfs_opnum4.OP_SETCLIENTID, MustNot, c => Ops(Op(nfs_opnum4.OP_SETCLIENTID, w =>
                {
                    w.WriteFixedOpaque(new byte[8]);
                    Nfs42ComplianceXdr.Text(w, "setclientid-owner");
                    w.WriteUInt32(0x40000000U);
                    Nfs42ComplianceXdr.Text(w, "tcp");
                    Nfs42ComplianceXdr.Text(w, "127.0.0.1.8.1");
                    w.WriteUInt32(1U);
                })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("SETCLIENTID_CONFIRM", nfs_opnum4.OP_SETCLIENTID_CONFIRM, MustNot, c => Ops(Op(nfs_opnum4.OP_SETCLIENTID_CONFIRM, w => { w.WriteUInt64(c.ClientId); w.WriteFixedOpaque(new byte[8]); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("RELEASE_LOCKOWNER", nfs_opnum4.OP_RELEASE_LOCKOWNER, MustNot, c => Ops(Op(nfs_opnum4.OP_RELEASE_LOCKOWNER, w => Nfs42ComplianceXdr.LockOwner(w, c.ClientId, "lock-owner"))), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("GET_DIR_DELEGATION", nfs_opnum4.OP_GET_DIR_DELEGATION, Optional, c => On(c.DirectoryHandle, Op(nfs_opnum4.OP_GET_DIR_DELEGATION, w =>
                {
                    w.WriteBoolean(false);
                    Nfs42ComplianceXdr.Bitmap(w);
                    w.WriteInt64(0L);
                    w.WriteUInt32(0U);
                    w.WriteInt64(0L);
                    w.WriteUInt32(0U);
                    Nfs42ComplianceXdr.Bitmap(w);
                    Nfs42ComplianceXdr.Bitmap(w);
                })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("GETDEVICEINFO", nfs_opnum4.OP_GETDEVICEINFO, Optional, c => Ops(Op(nfs_opnum4.OP_GETDEVICEINFO, w => { w.WriteFixedOpaque(new byte[16]); w.WriteUInt32(FilesLayout); w.WriteUInt32(4096U); Nfs42ComplianceXdr.Bitmap(w); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("GETDEVICELIST", nfs_opnum4.OP_GETDEVICELIST, MustNot, c => On(c.RootHandle, Op(nfs_opnum4.OP_GETDEVICELIST, w => { w.WriteUInt32(FilesLayout); w.WriteUInt32(16U); w.WriteUInt64(0UL); w.WriteFixedOpaque(new byte[8]); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("LAYOUTCOMMIT", nfs_opnum4.OP_LAYOUTCOMMIT, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_LAYOUTCOMMIT, w =>
                {
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(1UL);
                    w.WriteBoolean(false);
                    Nfs42ComplianceXdr.BogusStateId(w);
                    w.WriteBoolean(false);
                    w.WriteBoolean(false);
                    w.WriteUInt32(FilesLayout);
                    w.WriteVariableOpaque(Array.Empty<byte>());
                })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("LAYOUTGET", nfs_opnum4.OP_LAYOUTGET, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_LAYOUTGET, w =>
                {
                    w.WriteBoolean(false);
                    w.WriteUInt32(FilesLayout);
                    w.WriteUInt32(1U);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(4096UL);
                    w.WriteUInt64(0UL);
                    Nfs42ComplianceXdr.BogusStateId(w);
                    w.WriteUInt32(4096U);
                })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("LAYOUTRETURN", nfs_opnum4.OP_LAYOUTRETURN, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_LAYOUTRETURN, w => { w.WriteBoolean(false); w.WriteUInt32(FilesLayout); w.WriteUInt32(1U); w.WriteUInt32(3U); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("WANT_DELEGATION", nfs_opnum4.OP_WANT_DELEGATION, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_WANT_DELEGATION, w => { w.WriteUInt32(0x0100U); w.WriteUInt32((uint)open_claim_type4.CLAIM_FH); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("COPY_NOTIFY", nfs_opnum4.OP_COPY_NOTIFY, "RFC 7862 13, 15.3 (OPTIONAL, COPYer)", c => On(c.FileHandle, Op(nfs_opnum4.OP_COPY_NOTIFY, w => { Nfs42ComplianceXdr.AnonymousStateId(w); w.WriteUInt32((uint)netloc_type4.NL4_NAME); Nfs42ComplianceXdr.Text(w, "destination.example"); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("LAYOUTERROR", nfs_opnum4.OP_LAYOUTERROR, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_LAYOUTERROR, w => { w.WriteUInt64(0UL); w.WriteUInt64(1UL); Nfs42ComplianceXdr.BogusStateId(w); w.WriteUInt32(0U); })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("LAYOUTSTATS", nfs_opnum4.OP_LAYOUTSTATS, Optional, c => On(c.FileHandle, Op(nfs_opnum4.OP_LAYOUTSTATS, w =>
                {
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(1UL);
                    Nfs42ComplianceXdr.BogusStateId(w);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(0UL);
                    w.WriteFixedOpaque(new byte[16]);
                    w.WriteUInt32(FilesLayout);
                    w.WriteVariableOpaque(Array.Empty<byte>());
                })), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("OFFLOAD_CANCEL", nfs_opnum4.OP_OFFLOAD_CANCEL, "RFC 7862 13, 15.8 (OPTIONAL)", c => On(c.FileHandle, Op(nfs_opnum4.OP_OFFLOAD_CANCEL, Nfs42ComplianceXdr.BogusStateId)), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("OFFLOAD_STATUS", nfs_opnum4.OP_OFFLOAD_STATUS, "RFC 7862 13, 15.9 (OPTIONAL)", c => On(c.FileHandle, Op(nfs_opnum4.OP_OFFLOAD_STATUS, Nfs42ComplianceXdr.BogusStateId)), nfsstat4.NFS4ERR_NOTSUPP),
                new Nfs42ComplianceProbe("WRITE_SAME", nfs_opnum4.OP_WRITE_SAME, "RFC 7862 13, 15.12 (OPTIONAL, ADB)", c => On(c.FileHandle, Op(nfs_opnum4.OP_WRITE_SAME, w =>
                {
                    Nfs42ComplianceXdr.AnonymousStateId(w);
                    w.WriteUInt32((uint)stable_how4.FILE_SYNC4);
                    w.WriteUInt64(0UL);
                    w.WriteUInt64(512UL);
                    w.WriteUInt64(1UL);
                    w.WriteUInt64(0UL);
                    w.WriteUInt32(0U);
                    w.WriteUInt64(0UL);
                    w.WriteVariableOpaque(new byte[] { 0x01 });
                })), nfsstat4.NFS4ERR_NOTSUPP),
            };
        }

        private static byte[] Op(nfs_opnum4 operation, Action<XdrWriter>? arguments)
        {
            return Nfs42ComplianceXdr.Op(operation, arguments);
        }

        private static byte[] Encode(nfs_argop4 operation)
        {
            return Nfs42ComplianceXdr.Encode(operation);
        }

        private static IReadOnlyList<byte[]> Ops(params byte[][] operations)
        {
            return operations;
        }

        private static IReadOnlyList<byte[]> AfterReclaimComplete(byte[] handle, byte[] operation)
        {
            // RFC 8881 18.51.3: a client sends RECLAIM_COMPLETE before its first non-reclaim OPEN; until then, during the
            // grace period, the server may refuse it with NFS4ERR_GRACE (RFC 8881 8.4.2.1).
            return new[] { Op(nfs_opnum4.OP_RECLAIM_COMPLETE, w => w.WriteBoolean(false)), Encode(Nfs42ComplianceOps.PutFh(handle)), operation };
        }

        private static IReadOnlyList<byte[]> Link(byte[] source, byte[] targetDirectory, string name)
        {
            return Ops(
                Encode(Nfs42ComplianceOps.PutFh(source)),
                Encode(Nfs42ComplianceOps.SaveFh()),
                Encode(Nfs42ComplianceOps.PutFh(targetDirectory)),
                Op(nfs_opnum4.OP_LINK, w => Nfs42ComplianceXdr.Text(w, name)));
        }

        private static IReadOnlyList<byte[]> On(byte[] handle, byte[] operation)
        {
            return new[] { Encode(Nfs42ComplianceOps.PutFh(handle)), operation };
        }
    }
}
