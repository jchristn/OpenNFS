namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 directory operations: LOOKUP, CREATE, REMOVE, RENAME, LINK, READLINK, READDIR and SECINFO
    /// (RFC 7530 Sections 16.4, 16.9, 16.13, 16.24 to 16.27 and 16.31).
    /// </summary>
    internal static class Nfs40NamespaceComplianceCases
    {
        private const int Type = 1;
        private const int Change = 3;
        private const int Size = 4;
        private const int RdattrError = 11;
        private const int FileId = 20;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("LookupPositive", "RFC 7530 16.13: LOOKUP of a file sets the current filehandle to it", Names("LOOKUP"), Names(), LookupPositiveAsync),
                Server("LookupErrors", "RFC 7530 16.13: LOOKUP errors NOENT, NOTDIR, SYMLINK, INVAL (empty name), NAMETOOLONG, BADNAME and NOFILEHANDLE", Names("LOOKUP"), Names("LOOKUP:NFS4ERR_NOENT", "LOOKUP:NFS4ERR_NOTDIR", "LOOKUP:NFS4ERR_SYMLINK", "LOOKUP:NFS4ERR_INVAL", "LOOKUP:NFS4ERR_NAMETOOLONG", "LOOKUP:NFS4ERR_BADNAME", "LOOKUP:NFS4ERR_NOFILEHANDLE"), LookupErrorsAsync),
                Server("CreatePositive", "RFC 7530 16.4: CREATE makes a directory and a symbolic link, returns change_info and sets the current filehandle to the new object", Names("CREATE"), Names(), CreatePositiveAsync),
                Server("CreateErrors", "RFC 7530 16.4: CREATE errors EXIST, BADTYPE (regular file), NOTDIR, INVAL, NAMETOOLONG, ROFS and NOFILEHANDLE", Names("CREATE"), Names("CREATE:NFS4ERR_EXIST", "CREATE:NFS4ERR_BADTYPE", "CREATE:NFS4ERR_NOTDIR", "CREATE:NFS4ERR_INVAL", "CREATE:NFS4ERR_NAMETOOLONG", "CREATE:NFS4ERR_ROFS", "CREATE:NFS4ERR_NOFILEHANDLE"), CreateErrorsAsync),
                Server("RemovePositive", "RFC 7530 16.26: REMOVE deletes a file and an empty directory and returns change_info", Names("REMOVE"), Names(), RemovePositiveAsync),
                Server("RemoveErrors", "RFC 7530 16.26: REMOVE errors NOENT, NOTEMPTY, NOTDIR, INVAL, ROFS and NOFILEHANDLE", Names("REMOVE"), Names("REMOVE:NFS4ERR_NOENT", "REMOVE:NFS4ERR_NOTEMPTY", "REMOVE:NFS4ERR_NOTDIR", "REMOVE:NFS4ERR_INVAL", "REMOVE:NFS4ERR_ROFS", "REMOVE:NFS4ERR_NOFILEHANDLE"), RemoveErrorsAsync),
                Server("RenamePositive", "RFC 7530 16.27: RENAME moves an entry between directories and returns source and target change_info", Names("RENAME"), Names(), RenamePositiveAsync),
                Server("RenameErrors", "RFC 7530 16.27: RENAME errors NOENT, EXIST (onto a non-empty directory), NOTDIR, NOFILEHANDLE (no saved filehandle), INVAL and XDEV or ROFS into a read-only export", Names("RENAME"), Names("RENAME:NFS4ERR_NOENT", "RENAME:NFS4ERR_EXIST", "RENAME:NFS4ERR_NOTDIR", "RENAME:NFS4ERR_NOFILEHANDLE", "RENAME:NFS4ERR_INVAL", "RENAME:NFS4ERR_ROFS"), RenameErrorsAsync),
                Server("LinkPositive", "RFC 7530 16.9: LINK makes a hard link to the saved filehandle and returns change_info", Names("LINK"), Names(), LinkPositiveAsync),
                ServerRaw("LinkSharesFileIdAndNumLinks", "RFC 7530 5.8.2.6 and 5.8.2.21: a hard link and its original report the same fileid, and numlinks counts both", Names("LINK"), Names(), cancellationToken => WithServerAsync(LinkSharesFileIdAsync, cancellationToken), KnownViolations.HardLinkFileId),
                Server("LinkErrors", "RFC 7530 16.9: LINK errors EXIST, ISDIR (saved filehandle is a directory), NOTDIR, NOFILEHANDLE and XDEV or ROFS into a read-only export", Names("LINK"), Names("LINK:NFS4ERR_EXIST", "LINK:NFS4ERR_ISDIR", "LINK:NFS4ERR_NOTDIR", "LINK:NFS4ERR_NOFILEHANDLE", "LINK:NFS4ERR_ROFS"), LinkErrorsAsync),
                Server("ReadLinkPositiveAndErrors", "RFC 7530 16.25: READLINK returns the link text; NFS4ERR_INVAL on any object that is not NF4LNK (16.25.4), NOFILEHANDLE without a filehandle", Names("READLINK"), Names("READLINK:NFS4ERR_INVAL", "READLINK:NFS4ERR_NOFILEHANDLE"), ReadLinkAsync),
                Server("ReadDirPositive", "RFC 7530 16.24: READDIR lists every entry once with requested attributes, cookies resume the listing and eof ends it; . and .. are not returned", Names("READDIR"), Names(), ReadDirPositiveAsync),
                Server("ReadDirErrors", "RFC 7530 16.24: READDIR errors NOTDIR, BAD_COOKIE, NOT_SAME (stale cookie verifier), TOOSMALL and NOFILEHANDLE", Names("READDIR"), Names("READDIR:NFS4ERR_NOTDIR", "READDIR:NFS4ERR_BAD_COOKIE", "READDIR:NFS4ERR_NOT_SAME", "READDIR:NFS4ERR_TOOSMALL", "READDIR:NFS4ERR_NOFILEHANDLE"), ReadDirErrorsAsync),
                Server("SecInfoPositiveAndErrors", "RFC 7530 16.31: SECINFO lists AUTH_SYS for a name and the current filehandle keeps its value; NOENT, NOTDIR, INVAL and NOFILEHANDLE", Names("SECINFO"), Names("SECINFO:NFS4ERR_NOENT", "SECINFO:NFS4ERR_NOTDIR", "SECINFO:NFS4ERR_INVAL", "SECINFO:NFS4ERR_NOFILEHANDLE"), SecInfoAsync),
            };
        }

        internal static void CheckChangeInfo(change_info4? info, string what)
        {
            Nfs40Check.That(info is not null && info.before is not null && info.after is not null, what + " returns change_info4.");
            Nfs40Check.That(info!.after!.Value != info.before!.Value, what + ": change_info4 after must differ from before when the directory changed (RFC 7530 3.3.3).");
        }

        private static async Task LookupPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.GetFh(), Nfs40Ops.GetAttr(Type, Size)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "LOOKUP file.txt");
            Nfs40Check.That(result.resarray!.Length == 4, "One result per operation.");
            Nfs40AttributeValues attributes = Nfs40AttributeValues.Decode(result.resarray[3].opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(attributes.Number(Type) == (ulong)nfs_ftype4.NF4REG, "LOOKUP makes the file current.");
            Nfs40Check.That(attributes.Number(Size) == (ulong)Nfs40ComplianceServer.FileContent.Length, "The file has its size.");
            COMPOUND4res directory = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("sub"), Nfs40Ops.GetAttr(Type)).ConfigureAwait(false);
            Nfs40Check.Ok(directory, "LOOKUP sub");
            Nfs40Check.That(Nfs40AttributeValues.Decode(directory.resarray![2].opgetattr!.resok4!.obj_attributes!).Number(Type) == (ulong)nfs_ftype4.NF4DIR, "sub is a directory.");
        }

        private static async Task LookupErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("missing")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOENT, "LOOKUP of a missing name");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Lookup("x")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOTDIR, "LOOKUP in a file");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "sub")).ConfigureAwait(false), "CREATE symlink");
            Nfs40Check.Fails(await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.Lookup("x")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_SYMLINK, "LOOKUP in a symbolic link");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(string.Empty)).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_INVAL, "LOOKUP of a zero-length name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(new string('n', 300))).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NAMETOOLONG, "LOOKUP of a 300-byte name");
            COMPOUND4res invalidUtf8 = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.LookupBytes(new byte[] { 0x61, 0xFF, 0xFE })).ConfigureAwait(false);
            nfsstat4? invalidUtf8Status = invalidUtf8.status;
            Nfs40Check.That(
                invalidUtf8Status == nfsstat4.NFS4ERR_INVAL || invalidUtf8Status == nfsstat4.NFS4ERR_BADCHAR || invalidUtf8Status == nfsstat4.NFS4ERR_BADNAME,
                "LOOKUP of a name that is not UTF-8 is NFS4ERR_INVAL (RFC 7530 12.7) or BADCHAR/BADNAME, got " + invalidUtf8Status + ".");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("a/b")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_BADNAME, "LOOKUP of a name holding '/'");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Lookup("file.txt")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOFILEHANDLE, "LOOKUP without a filehandle");
        }

        private static async Task CreatePositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res directory = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateDirectory("made"), Nfs40Ops.GetAttr(Type), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(directory, "CREATE NF4DIR");
            CREATE4resok created = directory.resarray![1].opcreate!.resok4!;
            CheckChangeInfo(created.cinfo, "CREATE");
            Nfs40Check.That(created.attrset is not null, "CREATE returns attrset.");
            Nfs40Check.That(Nfs40AttributeValues.Decode(directory.resarray[2].opgetattr!.resok4!.obj_attributes!).Number(Type) == (ulong)nfs_ftype4.NF4DIR, "The current filehandle is the new directory.");
            Nfs40Check.That(Directory.Exists(server.HostPath("made")), "The directory exists on the host.");

            COMPOUND4res link = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("made-link", "made"), Nfs40Ops.GetAttr(Type), Nfs40Ops.ReadLink()).ConfigureAwait(false);
            Nfs40Check.Ok(link, "CREATE NF4LNK");
            CheckChangeInfo(link.resarray![1].opcreate!.resok4!.cinfo, "CREATE NF4LNK");
            Nfs40Check.That(Nfs40AttributeValues.Decode(link.resarray[2].opgetattr!.resok4!.obj_attributes!).Number(Type) == (ulong)nfs_ftype4.NF4LNK, "The current filehandle is the new link.");
            Nfs40Check.That(Encoding.UTF8.GetString(link.resarray[3].opreadlink!.resok4!.link!.Value!) == "made", "The link holds its target.");
        }

        private static async Task CreateErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateDirectory("sub")).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST, "CREATE of an existing name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(nfs_ftype4.NF4REG, "regular", null)).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_BADTYPE, "CREATE of NF4REG (regular files are made by OPEN)");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.CreateDirectory("d")).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_NOTDIR, "CREATE in a file");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateDirectory(string.Empty)).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_INVAL, "CREATE of a zero-length name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateDirectory(new string('n', 300))).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_NAMETOOLONG, "CREATE of a 300-byte name");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.CreateDirectory("d")).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_ROFS, "CREATE in a read-only export");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.CreateDirectory("d")).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_NOFILEHANDLE, "CREATE without a filehandle");
        }

        private static async Task RemovePositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            File.WriteAllText(server.HostPath("remove-me.txt"), "x");
            COMPOUND4res file = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove("remove-me.txt"), Nfs40Ops.Lookup("remove-me.txt")).ConfigureAwait(false);
            Nfs40Check.Fails(file, nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOENT, "LOOKUP after REMOVE");
            CheckChangeInfo(file.resarray![1].opremove!.resok4!.cinfo, "REMOVE");
            Nfs40Check.That(!File.Exists(server.HostPath("remove-me.txt")), "The file is gone from the host.");
            COMPOUND4res directory = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove("sub")).ConfigureAwait(false);
            Nfs40Check.Ok(directory, "REMOVE of an empty directory");
            Nfs40Check.That(!Directory.Exists(server.HostPath("sub")), "The directory is gone from the host.");
        }

        private static async Task RemoveErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            File.WriteAllText(server.HostPath("sub/inner.txt"), "x");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove("missing")).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOENT, "REMOVE of a missing name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove("sub")).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOTEMPTY, "REMOVE of a non-empty directory");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Remove("x")).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOTDIR, "REMOVE in a file");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove(string.Empty)).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_INVAL, "REMOVE of a zero-length name");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.Remove("readme.txt")).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_ROFS, "REMOVE in a read-only export");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Remove("file.txt")).ConfigureAwait(false), nfs_opnum4.OP_REMOVE, nfsstat4.NFS4ERR_NOFILEHANDLE, "REMOVE without a filehandle");
        }

        private static async Task RenamePositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.SaveFh(),
                Nfs40Ops.Lookup("sub"),
                Nfs40Ops.Rename("file.txt", "moved.txt"),
                Nfs40Ops.Lookup("moved.txt"),
                Nfs40Ops.GetAttr(Size)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "RENAME file.txt to sub/moved.txt");
            RENAME4resok renamed = result.resarray![3].oprename!.resok4!;
            CheckChangeInfo(renamed.source_cinfo, "RENAME source");
            CheckChangeInfo(renamed.target_cinfo, "RENAME target");
            Nfs40Check.That(File.Exists(server.HostPath("sub/moved.txt")) && !File.Exists(server.HostPath("file.txt")), "The file moved on the host.");
            COMPOUND4res same = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("sub"), Nfs40Ops.SaveFh(), Nfs40Ops.Rename("moved.txt", "moved.txt")).ConfigureAwait(false);
            Nfs40Check.Ok(same, "RENAME onto itself is a successful no-op (RFC 7530 16.27.5)");
        }

        private static async Task RenameErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(server.HostPath("full"));
            File.WriteAllText(server.HostPath("full/inner.txt"), "x");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.Rename("missing", "x")).ConfigureAwait(false), nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_NOENT, "RENAME of a missing name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.Rename("sub", "full")).ConfigureAwait(false), nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_EXIST, "RENAME of a directory onto a non-empty directory");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.Rename("file.txt", "x")).ConfigureAwait(false), nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_NOTDIR, "RENAME into a file");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Rename("file.txt", "x")).ConfigureAwait(false), nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_NOFILEHANDLE, "RENAME without a saved filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.Rename(string.Empty, "x")).ConfigureAwait(false), nfs_opnum4.OP_RENAME, nfsstat4.NFS4ERR_INVAL, "RENAME of a zero-length name");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res crossExport = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.PutFh(readOnly), Nfs40Ops.Rename("file.txt", "x")).ConfigureAwait(false);
            nfsstat4 crossStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(crossExport));
            Nfs40Check.That(crossStatus == nfsstat4.NFS4ERR_XDEV || crossStatus == nfsstat4.NFS4ERR_ROFS, "RENAME into another (read-only) export is NFS4ERR_XDEV or NFS4ERR_ROFS, got " + crossStatus + Nfs40Check.Describe(crossExport) + ".");
        }

        private static async Task LinkPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Lookup("file.txt"),
                Nfs40Ops.SaveFh(),
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Lookup("sub"),
                Nfs40Ops.Link("hard.txt"),
                Nfs40Ops.Lookup("hard.txt"),
                Nfs40Ops.GetAttr(FileId, 35)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "LINK sub/hard.txt to file.txt");
            CheckChangeInfo(result.resarray![5].oplink!.resok4!.cinfo, "LINK");
            Nfs40AttributeValues linked = Nfs40AttributeValues.Decode(result.resarray[7].opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(linked.Has(FileId) && linked.Has(35), "The link has a fileid and numlinks.");
        }

        private static async Task LinkSharesFileIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.SaveFh(), Nfs40Ops.PutRootFh(), Nfs40Ops.Link("hard.txt"), Nfs40Ops.Lookup("hard.txt"), Nfs40Ops.GetAttr(FileId)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "LINK hard.txt to file.txt");
            COMPOUND4res original = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetAttr(FileId)).ConfigureAwait(false);
            ulong linkedId = Nfs40AttributeValues.Decode(Nfs40Check.Last(result).opgetattr!.resok4!.obj_attributes!).Number(FileId);
            ulong originalId = Nfs40AttributeValues.Decode(Nfs40Check.Last(original).opgetattr!.resok4!.obj_attributes!).Number(FileId);
            Nfs40Check.That(linkedId == originalId, "The link and the original report the same fileid.");
            COMPOUND4res links = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetAttr(35)).ConfigureAwait(false);
            ulong count = Nfs40AttributeValues.Decode(Nfs40Check.Last(links).opgetattr!.resok4!.obj_attributes!).Number(35);
            Nfs40Check.That(count == 2UL, "numlinks is 2 after LINK, got " + count + ".");
        }

        private static async Task LinkErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.SaveFh(), Nfs40Ops.PutRootFh(), Nfs40Ops.Link("sub")).ConfigureAwait(false), nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_EXIST, "LINK onto an existing name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("sub"), Nfs40Ops.SaveFh(), Nfs40Ops.PutRootFh(), Nfs40Ops.Link("dirlink")).ConfigureAwait(false), nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_ISDIR, "LINK of a directory");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.SaveFh(), Nfs40Ops.Link("x")).ConfigureAwait(false), nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_NOTDIR, "LINK into a file");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Link("x")).ConfigureAwait(false), nfs_opnum4.OP_LINK, nfsstat4.NFS4ERR_NOFILEHANDLE, "LINK without a saved filehandle");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res crossExport = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.SaveFh(), Nfs40Ops.PutFh(readOnly), Nfs40Ops.Link("x")).ConfigureAwait(false);
            nfsstat4 linkCrossStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(crossExport));
            Nfs40Check.That(linkCrossStatus == nfsstat4.NFS4ERR_XDEV || linkCrossStatus == nfsstat4.NFS4ERR_ROFS, "LINK into another (read-only) export is NFS4ERR_XDEV or NFS4ERR_ROFS, got " + linkCrossStatus + ".");
        }

        private static async Task ReadLinkAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "some/target")).ConfigureAwait(false), "CREATE symlink");
            COMPOUND4res link = await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.ReadLink()).ConfigureAwait(false);
            Nfs40Check.Ok(link, "READLINK");
            Nfs40Check.That(Encoding.UTF8.GetString(Nfs40Check.Last(link).opreadlink!.resok4!.link!.Value!) == "some/target", "READLINK returns the target text.");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.ReadLink()).ConfigureAwait(false), nfs_opnum4.OP_READLINK, nfsstat4.NFS4ERR_INVAL, "READLINK of a regular file");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.ReadLink()).ConfigureAwait(false), nfs_opnum4.OP_READLINK, nfsstat4.NFS4ERR_INVAL, "READLINK of a directory");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.ReadLink()).ConfigureAwait(false), nfs_opnum4.OP_READLINK, nfsstat4.NFS4ERR_NOFILEHANDLE, "READLINK without a filehandle");
        }

        private static async Task ReadDirPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(server.HostPath("list"));
            HashSet<string> expected = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < 40; index++)
            {
                string name = "entry-" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllText(server.HostPath("list/" + name), name);
                expected.Add(name);
            }

            byte[] handle = await client.GetHandleAsync("list", cancellationToken).ConfigureAwait(false);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            bool eof = false;
            int rounds = 0;
            while (!eof)
            {
                Nfs40Check.That(++rounds < 100, "READDIR must reach eof.");
                COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.ReadDir(cookie, verifier, 256U, 1024U, Type, Size, RdattrError)).ConfigureAwait(false);
                Nfs40Check.Ok(result, "READDIR at cookie " + cookie);
                READDIR4resok page = result.resarray![1].opreaddir!.resok4!;
                Nfs40Check.That(page.cookieverf?.Value?.Length == 8, "READDIR returns an 8-byte cookie verifier.");
                verifier = page.cookieverf!.Value!;
                entry4? entry = page.reply!.entries;
                Nfs40Check.That(entry is not null || page.reply.eof, "A READDIR page without eof returns entries.");
                while (entry is not null)
                {
                    string name = Encoding.UTF8.GetString(entry.name!.Value!.Value!.Value!);
                    Nfs40Check.That(name != "." && name != "..", "READDIR does not return . or .. (RFC 7530 16.24.4).");
                    Nfs40Check.That(seen.Add(name), "READDIR returned " + name + " twice.");
                    Nfs40Check.That(entry.cookie!.Value > 2UL, "Cookies 0, 1 and 2 are reserved (RFC 7530 16.24.4), got " + entry.cookie.Value + ".");
                    Nfs40AttributeValues attributes = Nfs40AttributeValues.Decode(entry.attrs!);
                    Nfs40Check.That(attributes.Number(Type) == (ulong)nfs_ftype4.NF4REG && attributes.Number(Size) == (ulong)name.Length, "Entry " + name + " has its requested attributes.");
                    cookie = entry.cookie.Value;
                    entry = entry.nextentry;
                }

                eof = page.reply.eof;
            }

            Nfs40Check.That(seen.SetEquals(expected), "READDIR lists exactly the directory's entries (" + seen.Count + " of " + expected.Count + ").");
            Nfs40Check.That(rounds > 1, "A 1024-byte maxcount spreads 40 entries over several replies.");
        }

        private static async Task ReadDirErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 4096U, 8192U)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOTDIR, "READDIR of a file");
            COMPOUND4res badCookie = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.ReadDir(0x7777777777UL, new byte[8], 4096U, 8192U)).ConfigureAwait(false);
            nfsstat4? badCookieStatus = badCookie.status;
            Nfs40Check.That(badCookieStatus == nfsstat4.NFS4ERR_BAD_COOKIE || badCookieStatus == nfsstat4.NFS4ERR_NOT_SAME, "READDIR with a cookie the server never issued is NFS4ERR_BAD_COOKIE, got " + badCookieStatus + ".");
            COMPOUND4res first = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.ReadDir(0UL, new byte[8], 4096U, 8192U)).ConfigureAwait(false);
            Nfs40Check.Ok(first, "READDIR");
            READDIR4resok firstPage = first.resarray![1].opreaddir!.resok4!;
            ulong lastCookie = firstPage.reply!.entries!.cookie!.Value;
            byte[] wrongVerifier = (byte[])firstPage.cookieverf!.Value!.Clone();
            wrongVerifier[0] ^= 0xFF;
            COMPOUND4res notSame = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.ReadDir(lastCookie, wrongVerifier, 4096U, 8192U)).ConfigureAwait(false);
            nfsstat4? notSameStatus = notSame.status;
            Nfs40Check.That(notSameStatus == nfsstat4.NFS4ERR_NOT_SAME || notSameStatus == nfsstat4.NFS4ERR_BAD_COOKIE, "READDIR with a wrong cookie verifier is NFS4ERR_NOT_SAME, got " + notSameStatus + ".");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.ReadDir(0UL, new byte[8], 8U, 16U, Type)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_TOOSMALL, "READDIR with a maxcount too small for one entry");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 4096U, 8192U)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOFILEHANDLE, "READDIR without a filehandle");
        }

        private static async Task SecInfoAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SecInfo("file.txt"), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.That(result.resarray!.Length == 3, "SECINFO then GETFH" + Nfs40Check.Describe(result) + ".");
            Nfs40Check.That(Nfs40Ops.StatusOf(result.resarray[1]) == nfsstat4.NFS4_OK, "SECINFO of an existing name succeeds" + Nfs40Check.Describe(result) + ".");
            secinfo4[] flavors = result.resarray[1].opsecinfo!.resok4!.Value ?? Array.Empty<secinfo4>();
            bool hasSys = false;
            for (int index = 0; index < flavors.Length; index++)
            {
                hasSys |= flavors[index].flavor == 1U;
            }

            Nfs40Check.That(hasSys, "SECINFO lists AUTH_SYS, which the export accepts.");
            Nfs40Check.Ok(result, "PUTROOTFH, SECINFO, GETFH (on success the current filehandle retains its value, RFC 7530 16.31.4)");
            byte[] root = await client.GetHandleAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(result.resarray[2].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(root), "GETFH after SECINFO returns the directory.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SecInfo("missing")).ConfigureAwait(false), nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_NOENT, "SECINFO of a missing name");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SecInfo("x")).ConfigureAwait(false), nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_NOTDIR, "SECINFO in a file");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "sub")).ConfigureAwait(false), "CREATE symlink");
            Nfs40Check.Fails(await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.SecInfo("x")).ConfigureAwait(false), nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_NOTDIR, "SECINFO in a symbolic link (NFS4ERR_NOTDIR, the only listed error for a non-directory)");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SecInfo(string.Empty)).ConfigureAwait(false), nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_INVAL, "SECINFO of a zero-length name");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.SecInfo("file.txt")).ConfigureAwait(false), nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_NOFILEHANDLE, "SECINFO without a filehandle");
        }
    }
}
