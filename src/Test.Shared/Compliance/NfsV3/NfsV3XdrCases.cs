namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// XDR round-trip cases for the arguments and results of every NFSv3 procedure (RFC 1813 3.3, RFC 4506), with
    /// samples that set every field and both arms of each result union.
    /// </summary>
    internal static class NfsV3XdrCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV3;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Xdr(Protocol, "NullArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: NULL arguments and results encode, decode and re-encode unchanged", new[] { "NULL" }, NullAsync),
                ComplianceCases.Xdr(Protocol, "GetattrArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: GETATTR arguments and results encode, decode and re-encode unchanged", new[] { "GETATTR" }, GetattrAsync),
                ComplianceCases.Xdr(Protocol, "SetattrArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: SETATTR arguments and results encode, decode and re-encode unchanged", new[] { "SETATTR" }, SetattrAsync),
                ComplianceCases.Xdr(Protocol, "LookupArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: LOOKUP arguments and results encode, decode and re-encode unchanged", new[] { "LOOKUP" }, LookupAsync),
                ComplianceCases.Xdr(Protocol, "AccessArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: ACCESS arguments and results encode, decode and re-encode unchanged", new[] { "ACCESS" }, AccessAsync),
                ComplianceCases.Xdr(Protocol, "ReadlinkArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: READLINK arguments and results encode, decode and re-encode unchanged", new[] { "READLINK" }, ReadlinkAsync),
                ComplianceCases.Xdr(Protocol, "ReadArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: READ arguments and results encode, decode and re-encode unchanged", new[] { "READ" }, ReadAsync),
                ComplianceCases.Xdr(Protocol, "WriteArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: WRITE arguments and results encode, decode and re-encode unchanged", new[] { "WRITE" }, WriteAsync),
                ComplianceCases.Xdr(Protocol, "CreateArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: CREATE arguments and results encode, decode and re-encode unchanged", new[] { "CREATE" }, CreateAsync),
                ComplianceCases.Xdr(Protocol, "MkdirArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: MKDIR arguments and results encode, decode and re-encode unchanged", new[] { "MKDIR" }, MkdirAsync),
                ComplianceCases.Xdr(Protocol, "SymlinkArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: SYMLINK arguments and results encode, decode and re-encode unchanged", new[] { "SYMLINK" }, SymlinkAsync),
                ComplianceCases.Xdr(Protocol, "MknodArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: MKNOD arguments and results encode, decode and re-encode unchanged", new[] { "MKNOD" }, MknodAsync),
                ComplianceCases.Xdr(Protocol, "RemoveArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: REMOVE arguments and results encode, decode and re-encode unchanged", new[] { "REMOVE" }, RemoveAsync),
                ComplianceCases.Xdr(Protocol, "RmdirArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: RMDIR arguments and results encode, decode and re-encode unchanged", new[] { "RMDIR" }, RmdirAsync),
                ComplianceCases.Xdr(Protocol, "RenameArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: RENAME arguments and results encode, decode and re-encode unchanged", new[] { "RENAME" }, RenameAsync),
                ComplianceCases.Xdr(Protocol, "LinkArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: LINK arguments and results encode, decode and re-encode unchanged", new[] { "LINK" }, LinkAsync),
                ComplianceCases.Xdr(Protocol, "ReaddirArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: READDIR arguments and results encode, decode and re-encode unchanged", new[] { "READDIR" }, ReaddirAsync),
                ComplianceCases.Xdr(Protocol, "ReaddirplusArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: READDIRPLUS arguments and results encode, decode and re-encode unchanged", new[] { "READDIRPLUS" }, ReaddirplusAsync),
                ComplianceCases.Xdr(Protocol, "FsstatArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: FSSTAT arguments and results encode, decode and re-encode unchanged", new[] { "FSSTAT" }, FsstatAsync),
                ComplianceCases.Xdr(Protocol, "FsinfoArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: FSINFO arguments and results encode, decode and re-encode unchanged", new[] { "FSINFO" }, FsinfoAsync),
                ComplianceCases.Xdr(Protocol, "PathconfArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: PATHCONF arguments and results encode, decode and re-encode unchanged", new[] { "PATHCONF" }, PathconfAsync),
                ComplianceCases.Xdr(Protocol, "CommitArgumentsAndResultsRoundTrip", "RFC 1813 3.3 and RFC 4506: COMMIT arguments and results encode, decode and re-encode unchanged", new[] { "COMMIT" }, CommitAsync),
            };
        }

        private static entry3list Entries()
        {
            entry3 second = new entry3 { fileid = new fileid3 { Value = V3Xdr.U64(2) }, name = new filename3 { Value = "b" }, cookie = V3Xdr.Cookie(2), nextentry = new entry3list() };
            entry3 first = new entry3 { fileid = new fileid3 { Value = V3Xdr.U64(1) }, name = new filename3 { Value = "a" }, cookie = V3Xdr.Cookie(1), nextentry = new entry3list { Value = second } };
            return new entry3list { Value = first };
        }

        private static entryplus3list PlusEntries()
        {
            entryplus3 second = new entryplus3 { fileid = new fileid3 { Value = V3Xdr.U64(2) }, name = new filename3 { Value = "b" }, cookie = V3Xdr.Cookie(2), name_attributes = V3Xdr.NoPostOp(), name_handle = new post_op_fh3 { handle_follows = false }, nextentry = new entryplus3list() };
            entryplus3 first = new entryplus3 { fileid = new fileid3 { Value = V3Xdr.U64(1) }, name = new filename3 { Value = "a" }, cookie = V3Xdr.Cookie(1), name_attributes = V3Xdr.SamplePostOp(), name_handle = V3Xdr.SamplePostOpFh(), nextentry = new entryplus3list { Value = second } };
            return new entryplus3list { Value = first };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.CheckVoid("NULL arguments and result");
            return Task.CompletedTask;
        }

        private static Task GetattrAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("GETATTR3args", new GETATTR3args { @object = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) }, static (v, w) => v.WriteTo(w), GETATTR3args.ReadFrom);
            XdrRoundTrip.Check("GETATTR3res ok", new GETATTR3res { status = nfsstat3.NFS3_OK, resok = new GETATTR3resok { obj_attributes = V3Xdr.SampleAttributes(ftype3.NF3DIR) } }, static (v, w) => v.WriteTo(w), GETATTR3res.ReadFrom);
            XdrRoundTrip.Check("GETATTR3res fail", new GETATTR3res { status = nfsstat3.NFS3ERR_STALE }, static (v, w) => v.WriteTo(w), GETATTR3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task SetattrAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("SETATTR3args", new SETATTR3args { @object = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), new_attributes = V3Xdr.Sattr(0x1ED), guard = new sattrguard3 { check = true, obj_ctime = V3Xdr.Time(5, 6) } }, static (v, w) => v.WriteTo(w), SETATTR3args.ReadFrom);
            XdrRoundTrip.Check("SETATTR3res ok", new SETATTR3res { status = nfsstat3.NFS3_OK, resok = new SETATTR3resok { obj_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), SETATTR3res.ReadFrom);
            XdrRoundTrip.Check("SETATTR3res fail", new SETATTR3res { status = nfsstat3.NFS3ERR_NOT_SYNC, resfail = new SETATTR3resfail { obj_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), SETATTR3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task LookupAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("LOOKUP3args", new LOOKUP3args { what = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name") }, static (v, w) => v.WriteTo(w), LOOKUP3args.ReadFrom);
            XdrRoundTrip.Check("LOOKUP3res ok", new LOOKUP3res { status = nfsstat3.NFS3_OK, resok = new LOOKUP3resok { @object = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), obj_attributes = V3Xdr.SamplePostOp(), dir_attributes = V3Xdr.NoPostOp() } }, static (v, w) => v.WriteTo(w), LOOKUP3res.ReadFrom);
            XdrRoundTrip.Check("LOOKUP3res fail", new LOOKUP3res { status = nfsstat3.NFS3ERR_NOENT, resfail = new LOOKUP3resfail { dir_attributes = V3Xdr.SamplePostOp() } }, static (v, w) => v.WriteTo(w), LOOKUP3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task AccessAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("ACCESS3args", new ACCESS3args { @object = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), access = V3Xdr.U32(0x3F) }, static (v, w) => v.WriteTo(w), ACCESS3args.ReadFrom);
            XdrRoundTrip.Check("ACCESS3res ok", new ACCESS3res { status = nfsstat3.NFS3_OK, resok = new ACCESS3resok { obj_attributes = V3Xdr.SamplePostOp(), access = V3Xdr.U32(0x1B) } }, static (v, w) => v.WriteTo(w), ACCESS3res.ReadFrom);
            XdrRoundTrip.Check("ACCESS3res fail", new ACCESS3res { status = nfsstat3.NFS3ERR_STALE, resfail = new ACCESS3resfail { obj_attributes = V3Xdr.NoPostOp() } }, static (v, w) => v.WriteTo(w), ACCESS3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task ReadlinkAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("READLINK3args", new READLINK3args { symlink = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) }, static (v, w) => v.WriteTo(w), READLINK3args.ReadFrom);
            XdrRoundTrip.Check("READLINK3res ok", new READLINK3res { status = nfsstat3.NFS3_OK, resok = new READLINK3resok { symlink_attributes = V3Xdr.SamplePostOp(), data = new nfspath3 { Value = "a/b/c" } } }, static (v, w) => v.WriteTo(w), READLINK3res.ReadFrom);
            XdrRoundTrip.Check("READLINK3res fail", new READLINK3res { status = nfsstat3.NFS3ERR_INVAL, resfail = new READLINK3resfail { symlink_attributes = V3Xdr.SamplePostOp() } }, static (v, w) => v.WriteTo(w), READLINK3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task ReadAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("READ3args", new READ3args { file = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), offset = V3Xdr.Offset(0x100000000UL), count = V3Xdr.Count(4096) }, static (v, w) => v.WriteTo(w), READ3args.ReadFrom);
            XdrRoundTrip.Check("READ3res ok", new READ3res { status = nfsstat3.NFS3_OK, resok = new READ3resok { file_attributes = V3Xdr.SamplePostOp(), count = V3Xdr.Count(5), eof = true, data = new byte[] { 1, 2, 3, 4, 5 } } }, static (v, w) => v.WriteTo(w), READ3res.ReadFrom);
            XdrRoundTrip.Check("READ3res fail", new READ3res { status = nfsstat3.NFS3ERR_ACCES, resfail = new READ3resfail { file_attributes = V3Xdr.SamplePostOp() } }, static (v, w) => v.WriteTo(w), READ3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task WriteAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("WRITE3args", new WRITE3args { file = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), offset = V3Xdr.Offset(7), count = V3Xdr.Count(3), stable = stable_how.DATA_SYNC, data = new byte[] { 9, 8, 7 } }, static (v, w) => v.WriteTo(w), WRITE3args.ReadFrom);
            XdrRoundTrip.Check("WRITE3res ok", new WRITE3res { status = nfsstat3.NFS3_OK, resok = new WRITE3resok { file_wcc = V3Xdr.SampleWcc(), count = V3Xdr.Count(3), committed = stable_how.FILE_SYNC, verf = new writeverf3 { Value = V3Xdr.Verifier(0x77) } } }, static (v, w) => v.WriteTo(w), WRITE3res.ReadFrom);
            XdrRoundTrip.Check("WRITE3res fail", new WRITE3res { status = nfsstat3.NFS3ERR_ROFS, resfail = new WRITE3resfail { file_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), WRITE3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task CreateAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("CREATE3args", new CREATE3args { where = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name"), how = new createhow3 { mode = createmode3.EXCLUSIVE, verf = new createverf3 { Value = V3Xdr.Verifier(0x42) } } }, static (v, w) => v.WriteTo(w), CREATE3args.ReadFrom);
            XdrRoundTrip.Check("CREATE3res ok", new CREATE3res { status = nfsstat3.NFS3_OK, resok = new CREATE3resok { obj = V3Xdr.SamplePostOpFh(), obj_attributes = V3Xdr.SamplePostOp(), dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), CREATE3res.ReadFrom);
            XdrRoundTrip.Check("CREATE3res fail", new CREATE3res { status = nfsstat3.NFS3ERR_EXIST, resfail = new CREATE3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), CREATE3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task MkdirAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("MKDIR3args", new MKDIR3args { where = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name"), attributes = V3Xdr.Sattr(0x1ED) }, static (v, w) => v.WriteTo(w), MKDIR3args.ReadFrom);
            XdrRoundTrip.Check("MKDIR3res ok", new MKDIR3res { status = nfsstat3.NFS3_OK, resok = new MKDIR3resok { obj = V3Xdr.SamplePostOpFh(), obj_attributes = V3Xdr.SamplePostOp(), dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), MKDIR3res.ReadFrom);
            XdrRoundTrip.Check("MKDIR3res fail", new MKDIR3res { status = nfsstat3.NFS3ERR_EXIST, resfail = new MKDIR3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), MKDIR3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task SymlinkAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("SYMLINK3args", new SYMLINK3args { where = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name"), symlink = new symlinkdata3 { symlink_attributes = V3Xdr.Sattr(0x1FF), symlink_data = new nfspath3 { Value = "../target" } } }, static (v, w) => v.WriteTo(w), SYMLINK3args.ReadFrom);
            XdrRoundTrip.Check("SYMLINK3res ok", new SYMLINK3res { status = nfsstat3.NFS3_OK, resok = new SYMLINK3resok { obj = V3Xdr.SamplePostOpFh(), obj_attributes = V3Xdr.SamplePostOp(), dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), SYMLINK3res.ReadFrom);
            XdrRoundTrip.Check("SYMLINK3res fail", new SYMLINK3res { status = nfsstat3.NFS3ERR_NAMETOOLONG, resfail = new SYMLINK3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), SYMLINK3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task MknodAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("MKNOD3args", new MKNOD3args { where = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name"), what = new mknoddata3 { type = ftype3.NF3CHR, device = new devicedata3 { dev_attributes = V3Xdr.Sattr(0x1B6), spec = new specdata3 { specdata1 = V3Xdr.U32(1), specdata2 = V3Xdr.U32(3) } } } }, static (v, w) => v.WriteTo(w), MKNOD3args.ReadFrom);
            XdrRoundTrip.Check("MKNOD3res ok", new MKNOD3res { status = nfsstat3.NFS3_OK, resok = new MKNOD3resok { obj = V3Xdr.SamplePostOpFh(), obj_attributes = V3Xdr.SamplePostOp(), dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), MKNOD3res.ReadFrom);
            XdrRoundTrip.Check("MKNOD3res fail", new MKNOD3res { status = nfsstat3.NFS3ERR_BADTYPE, resfail = new MKNOD3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), MKNOD3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task RemoveAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("REMOVE3args", new REMOVE3args { @object = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name") }, static (v, w) => v.WriteTo(w), REMOVE3args.ReadFrom);
            XdrRoundTrip.Check("REMOVE3res ok", new REMOVE3res { status = nfsstat3.NFS3_OK, resok = new REMOVE3resok { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), REMOVE3res.ReadFrom);
            XdrRoundTrip.Check("REMOVE3res fail", new REMOVE3res { status = nfsstat3.NFS3ERR_NOENT, resfail = new REMOVE3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), REMOVE3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task RmdirAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("RMDIR3args", new RMDIR3args { @object = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name") }, static (v, w) => v.WriteTo(w), RMDIR3args.ReadFrom);
            XdrRoundTrip.Check("RMDIR3res ok", new RMDIR3res { status = nfsstat3.NFS3_OK, resok = new RMDIR3resok { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), RMDIR3res.ReadFrom);
            XdrRoundTrip.Check("RMDIR3res fail", new RMDIR3res { status = nfsstat3.NFS3ERR_NOTEMPTY, resfail = new RMDIR3resfail { dir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), RMDIR3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task RenameAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("RENAME3args", new RENAME3args { from = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name"), to = V3Xdr.Dir(new byte[] { 9 }, "other") }, static (v, w) => v.WriteTo(w), RENAME3args.ReadFrom);
            XdrRoundTrip.Check("RENAME3res ok", new RENAME3res { status = nfsstat3.NFS3_OK, resok = new RENAME3resok { fromdir_wcc = V3Xdr.SampleWcc(), todir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), RENAME3res.ReadFrom);
            XdrRoundTrip.Check("RENAME3res fail", new RENAME3res { status = nfsstat3.NFS3ERR_XDEV, resfail = new RENAME3resfail { fromdir_wcc = V3Xdr.SampleWcc(), todir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), RENAME3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task LinkAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("LINK3args", new LINK3args { file = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), link = V3Xdr.Dir(new byte[] { 1, 2, 3, 4 }, "name") }, static (v, w) => v.WriteTo(w), LINK3args.ReadFrom);
            XdrRoundTrip.Check("LINK3res ok", new LINK3res { status = nfsstat3.NFS3_OK, resok = new LINK3resok { file_attributes = V3Xdr.SamplePostOp(), linkdir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), LINK3res.ReadFrom);
            XdrRoundTrip.Check("LINK3res fail", new LINK3res { status = nfsstat3.NFS3ERR_XDEV, resfail = new LINK3resfail { file_attributes = V3Xdr.SamplePostOp(), linkdir_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), LINK3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task ReaddirAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("READDIR3args", new READDIR3args { dir = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), cookie = V3Xdr.Cookie(12), cookieverf = new cookieverf3 { Value = V3Xdr.Verifier(3) }, count = V3Xdr.Count(4096) }, static (v, w) => v.WriteTo(w), READDIR3args.ReadFrom);
            XdrRoundTrip.Check("READDIR3res ok", new READDIR3res { status = nfsstat3.NFS3_OK, resok = new READDIR3resok { dir_attributes = V3Xdr.SamplePostOp(), cookieverf = new cookieverf3 { Value = V3Xdr.Verifier(3) }, reply = new dirlist3 { entries = Entries(), eof = true } } }, static (v, w) => v.WriteTo(w), READDIR3res.ReadFrom);
            XdrRoundTrip.Check("READDIR3res fail", new READDIR3res { status = nfsstat3.NFS3ERR_BAD_COOKIE, resfail = new READDIR3resfail { dir_attributes = V3Xdr.SamplePostOp() } }, static (v, w) => v.WriteTo(w), READDIR3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task ReaddirplusAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("READDIRPLUS3args", new READDIRPLUS3args { dir = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), cookie = V3Xdr.Cookie(12), cookieverf = new cookieverf3 { Value = V3Xdr.Verifier(3) }, dircount = V3Xdr.Count(1024), maxcount = V3Xdr.Count(8192) }, static (v, w) => v.WriteTo(w), READDIRPLUS3args.ReadFrom);
            XdrRoundTrip.Check("READDIRPLUS3res ok", new READDIRPLUS3res { status = nfsstat3.NFS3_OK, resok = new READDIRPLUS3resok { dir_attributes = V3Xdr.SamplePostOp(), cookieverf = new cookieverf3 { Value = V3Xdr.Verifier(3) }, reply = new dirlistplus3 { entries = PlusEntries(), eof = false } } }, static (v, w) => v.WriteTo(w), READDIRPLUS3res.ReadFrom);
            XdrRoundTrip.Check("READDIRPLUS3res fail", new READDIRPLUS3res { status = nfsstat3.NFS3ERR_TOOSMALL, resfail = new READDIRPLUS3resfail { dir_attributes = V3Xdr.SamplePostOp() } }, static (v, w) => v.WriteTo(w), READDIRPLUS3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task FsstatAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("FSSTAT3args", new FSSTAT3args { fsroot = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) }, static (v, w) => v.WriteTo(w), FSSTAT3args.ReadFrom);
            XdrRoundTrip.Check("FSSTAT3res ok", new FSSTAT3res { status = nfsstat3.NFS3_OK, resok = new FSSTAT3resok { obj_attributes = V3Xdr.SamplePostOp(), tbytes = V3Xdr.Size(1000), fbytes = V3Xdr.Size(600), abytes = V3Xdr.Size(500), tfiles = V3Xdr.Size(100), ffiles = V3Xdr.Size(60), afiles = V3Xdr.Size(50), invarsec = V3Xdr.U32(0) } }, static (v, w) => v.WriteTo(w), FSSTAT3res.ReadFrom);
            XdrRoundTrip.Check("FSSTAT3res fail", new FSSTAT3res { status = nfsstat3.NFS3ERR_IO, resfail = new FSSTAT3resfail { obj_attributes = V3Xdr.NoPostOp() } }, static (v, w) => v.WriteTo(w), FSSTAT3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task FsinfoAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("FSINFO3args", new FSINFO3args { fsroot = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) }, static (v, w) => v.WriteTo(w), FSINFO3args.ReadFrom);
            XdrRoundTrip.Check("FSINFO3res ok", new FSINFO3res { status = nfsstat3.NFS3_OK, resok = new FSINFO3resok { obj_attributes = V3Xdr.SamplePostOp(), rtmax = V3Xdr.U32(1048576), rtpref = V3Xdr.U32(65536), rtmult = V3Xdr.U32(4096), wtmax = V3Xdr.U32(1048576), wtpref = V3Xdr.U32(65536), wtmult = V3Xdr.U32(4096), dtpref = V3Xdr.U32(8192), maxfilesize = V3Xdr.Size(ulong.MaxValue), time_delta = V3Xdr.Time(0, 1), properties = V3Xdr.U32(0x1B) } }, static (v, w) => v.WriteTo(w), FSINFO3res.ReadFrom);
            XdrRoundTrip.Check("FSINFO3res fail", new FSINFO3res { status = nfsstat3.NFS3ERR_STALE, resfail = new FSINFO3resfail { obj_attributes = V3Xdr.NoPostOp() } }, static (v, w) => v.WriteTo(w), FSINFO3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task PathconfAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("PATHCONF3args", new PATHCONF3args { @object = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) }, static (v, w) => v.WriteTo(w), PATHCONF3args.ReadFrom);
            XdrRoundTrip.Check("PATHCONF3res ok", new PATHCONF3res { status = nfsstat3.NFS3_OK, resok = new PATHCONF3resok { obj_attributes = V3Xdr.SamplePostOp(), linkmax = V3Xdr.U32(32000), name_max = V3Xdr.U32(255), no_trunc = true, chown_restricted = true, case_insensitive = false, case_preserving = true } }, static (v, w) => v.WriteTo(w), PATHCONF3res.ReadFrom);
            XdrRoundTrip.Check("PATHCONF3res fail", new PATHCONF3res { status = nfsstat3.NFS3ERR_BADHANDLE, resfail = new PATHCONF3resfail { obj_attributes = V3Xdr.NoPostOp() } }, static (v, w) => v.WriteTo(w), PATHCONF3res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task CommitAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("COMMIT3args", new COMMIT3args { file = V3Xdr.Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), offset = V3Xdr.Offset(0), count = V3Xdr.Count(0) }, static (v, w) => v.WriteTo(w), COMMIT3args.ReadFrom);
            XdrRoundTrip.Check("COMMIT3res ok", new COMMIT3res { status = nfsstat3.NFS3_OK, resok = new COMMIT3resok { file_wcc = V3Xdr.SampleWcc(), verf = new writeverf3 { Value = V3Xdr.Verifier(0x77) } } }, static (v, w) => v.WriteTo(w), COMMIT3res.ReadFrom);
            XdrRoundTrip.Check("COMMIT3res fail", new COMMIT3res { status = nfsstat3.NFS3ERR_IO, resfail = new COMMIT3resfail { file_wcc = V3Xdr.SampleWcc() } }, static (v, w) => v.WriteTo(w), COMMIT3res.ReadFrom);
            return Task.CompletedTask;
        }
    }
}
