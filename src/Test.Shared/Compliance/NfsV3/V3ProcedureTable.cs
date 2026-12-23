namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// For every NFSv3 procedure that takes a filehandle (RFC 1813 3.3.1 to 3.3.21), builds a well-formed argument
    /// payload around a given file handle and directory handle, so one case can drive the same handle condition
    /// (stale, malformed) through every procedure. Every NFSv3 result starts with its nfsstat3, which is how the
    /// cases read the outcome.
    /// </summary>
    internal static class V3ProcedureTable
    {
        /// <summary>
        /// Gets the procedures with their argument builders. The builder receives the file handle and the directory
        /// handle; procedures that act on a directory use the directory handle.
        /// </summary>
        internal static IReadOnlyList<V3ProcedureRow> Rows { get; } = new List<V3ProcedureRow>
        {
            new V3ProcedureRow("GETATTR", V3Nfs.GetAttr, (f, d) => V3ComplianceRpc.Encode(new GETATTR3args { @object = V3Xdr.Fh(f) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("SETATTR", V3Nfs.SetAttr, (f, d) => V3ComplianceRpc.Encode(new SETATTR3args { @object = V3Xdr.Fh(f), new_attributes = V3Xdr.Sattr(0x1A4), guard = new sattrguard3 { check = false } }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("LOOKUP", V3Nfs.Lookup, (f, d) => V3ComplianceRpc.Encode(new LOOKUP3args { what = V3Xdr.Dir(d, "x") }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("ACCESS", V3Nfs.Access, (f, d) => V3ComplianceRpc.Encode(new ACCESS3args { @object = V3Xdr.Fh(f), access = V3Xdr.U32(1) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("READLINK", V3Nfs.ReadLink, (f, d) => V3ComplianceRpc.Encode(new READLINK3args { symlink = V3Xdr.Fh(f) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("READ", V3Nfs.Read, (f, d) => V3ComplianceRpc.Encode(new READ3args { file = V3Xdr.Fh(f), offset = V3Xdr.Offset(0), count = V3Xdr.Count(16) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("WRITE", V3Nfs.Write, (f, d) => V3ComplianceRpc.Encode(new WRITE3args { file = V3Xdr.Fh(f), offset = V3Xdr.Offset(0), count = V3Xdr.Count(1), stable = stable_how.FILE_SYNC, data = new byte[] { 1 } }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("CREATE", V3Nfs.Create, (f, d) => V3ComplianceRpc.Encode(new CREATE3args { where = V3Xdr.Dir(d, "c"), how = new createhow3 { mode = createmode3.GUARDED, obj_attributes = V3Xdr.Sattr() } }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("MKDIR", V3Nfs.MkDir, (f, d) => V3ComplianceRpc.Encode(new MKDIR3args { where = V3Xdr.Dir(d, "m"), attributes = V3Xdr.Sattr() }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("SYMLINK", V3Nfs.SymLink, (f, d) => V3ComplianceRpc.Encode(new SYMLINK3args { where = V3Xdr.Dir(d, "s"), symlink = new symlinkdata3 { symlink_attributes = V3Xdr.Sattr(), symlink_data = new nfspath3 { Value = "t" } } }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("MKNOD", V3Nfs.MkNod, (f, d) => V3ComplianceRpc.Encode(new MKNOD3args { where = V3Xdr.Dir(d, "n"), what = new mknoddata3 { type = ftype3.NF3FIFO, pipe_attributes = V3Xdr.Sattr() } }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("REMOVE", V3Nfs.Remove, (f, d) => V3ComplianceRpc.Encode(new REMOVE3args { @object = V3Xdr.Dir(d, "r") }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("RMDIR", V3Nfs.RmDir, (f, d) => V3ComplianceRpc.Encode(new RMDIR3args { @object = V3Xdr.Dir(d, "r") }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("RENAME", V3Nfs.Rename, (f, d) => V3ComplianceRpc.Encode(new RENAME3args { from = V3Xdr.Dir(d, "a"), to = V3Xdr.Dir(d, "b") }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("LINK", V3Nfs.Link, (f, d) => V3ComplianceRpc.Encode(new LINK3args { file = V3Xdr.Fh(f), link = V3Xdr.Dir(d, "l") }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("READDIR", V3Nfs.ReadDir, (f, d) => V3ComplianceRpc.Encode(new READDIR3args { dir = V3Xdr.Fh(d), cookie = V3Xdr.Cookie(0), cookieverf = new cookieverf3 { Value = new byte[8] }, count = V3Xdr.Count(4096) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("READDIRPLUS", V3Nfs.ReadDirPlus, (f, d) => V3ComplianceRpc.Encode(new READDIRPLUS3args { dir = V3Xdr.Fh(d), cookie = V3Xdr.Cookie(0), cookieverf = new cookieverf3 { Value = new byte[8] }, dircount = V3Xdr.Count(1024), maxcount = V3Xdr.Count(8192) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("FSSTAT", V3Nfs.FsStat, (f, d) => V3ComplianceRpc.Encode(new FSSTAT3args { fsroot = V3Xdr.Fh(f) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("FSINFO", V3Nfs.FsInfo, (f, d) => V3ComplianceRpc.Encode(new FSINFO3args { fsroot = V3Xdr.Fh(f) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("PATHCONF", V3Nfs.PathConf, (f, d) => V3ComplianceRpc.Encode(new PATHCONF3args { @object = V3Xdr.Fh(f) }, static (v, w) => v.WriteTo(w))),
            new V3ProcedureRow("COMMIT", V3Nfs.Commit, (f, d) => V3ComplianceRpc.Encode(new COMMIT3args { file = V3Xdr.Fh(f), offset = V3Xdr.Offset(0), count = V3Xdr.Count(0) }, static (v, w) => v.WriteTo(w))),
        };
    }
}
