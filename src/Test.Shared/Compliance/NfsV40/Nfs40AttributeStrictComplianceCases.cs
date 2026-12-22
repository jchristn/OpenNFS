namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 attribute and namespace requests the pynfs nfs4.0 suite checks strictly: write-only attributes in GETATTR
    /// and READDIR, the READDIR maxcount of an empty directory, the ACCESS bits per object type, read-only and unsupported
    /// attributes in SETATTR, CREATE and OPEN, the change attribute after SETATTR, LINK of a symbolic link, LOOKUP in a
    /// directory that may not be searched PUTFH of a malformed handle and CREATE of special files (RFC 7530 4.2.3, 5.5, 5.8.1.2, 5.8.1.4, 13.1.4.1, 16.1.4, 16.4.4,
    /// 16.7.4, 16.9, 16.13.4, 16.16.5, 16.20.4, 16.24.4 and 16.32.4).
    /// </summary>
    internal static class Nfs40AttributeStrictComplianceCases
    {
        private const int SupportedAttrs = 0;

        private const int Type = 1;

        private const int Change = 3;

        private const int Size = 4;

        private const int LinkSupport = 5;

        private const int Acl = 12;

        private const int Mode = 33;

        private const int NumLinks = 35;

        private const int TimeAccessSet = 48;

        private const int TimeModifySet = 54;

        private const uint AccessLookup = 0x02U;

        private const uint AccessDelete = 0x10U;

        private const uint AccessAll = 0x3FU;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("GetAttrWriteOnlyIsInval", "RFC 7530 5.5 and 16.7.4: GETATTR of the write-only time_access_set or time_modify_set is NFS4ERR_INVAL", Names("GETATTR"), Names("GETATTR:NFS4ERR_INVAL"), GetAttrWriteOnlyAsync),
                Server("ReadDirWriteOnlyAndEmptyMaxcount", "RFC 7530 16.24.4: READDIR of a write-only attribute is NFS4ERR_INVAL; maxcount counts READDIR4resok only, so 16 bytes list an empty directory and 15 are NFS4ERR_TOOSMALL", Names("READDIR"), Names("READDIR:NFS4ERR_INVAL", "READDIR:NFS4ERR_TOOSMALL"), ReadDirWriteOnlyAndMaxcountAsync),
                Server("AccessBitsPerType", "RFC 7530 16.1.4: supported is a subset of the request, and LOOKUP and DELETE are not supported for a regular file", Names("ACCESS"), Names(), AccessBitsPerTypeAsync),
                Server("SetAttrReadOnlyIsInval", "RFC 7530 16.32.4: SETATTR of a read-only attribute (supported_attrs) is NFS4ERR_INVAL, not NFS4ERR_ATTRNOTSUPP", Names("SETATTR"), Names("SETATTR:NFS4ERR_INVAL"), SetAttrReadOnlyAsync),
                Server("SetAttrModeChangesChange", "RFC 7530 5.8.1.4: every SETATTR of mode changes the change attribute, also several in one COMPOUND", Names("SETATTR"), Names(), SetAttrModeChangesChangeAsync),
                Server("CreateAttributes", "RFC 7530 16.4.4: CREATE sets createattrs and reports them in attrset; a read-only attribute is NFS4ERR_INVAL and an unsupported one (acl without an ACL host) NFS4ERR_ATTRNOTSUPP", Names("CREATE"), Names("CREATE:NFS4ERR_INVAL", "CREATE:NFS4ERR_ATTRNOTSUPP"), CreateAttributesAsync),
                Server("OpenUncheckedRecreateIgnoresAttributes", "RFC 7530 16.16.5: an UNCHECKED4 OPEN that finds the file does not use createattrs, except that size 0 truncates; a read-only createattr is NFS4ERR_INVAL", Names("OPEN"), Names("OPEN:NFS4ERR_INVAL"), OpenUncheckedRecreateAsync),
                Server("LinkSymbolicLink", "RFC 7530 16.9: LINK gives a symbolic link a second name, and numlinks counts both names", Names("LINK"), Names(), LinkSymbolicLinkAsync),
                Server("LookupUnsearchableDirectory", "RFC 7530 16.13.4: LOOKUP in a directory with mode 000 is NFS4ERR_ACCESS for a server that is not privileged, not NFS4ERR_NOENT", Names("LOOKUP"), Names("LOOKUP:NFS4ERR_ACCESS"), LookupUnsearchableDirectoryAsync),
                Server("CreateSpecialFiles", "RFC 7530 16.4.4 and 5.8.1.2: CREATE makes a named pipe and a socket that GETATTR and LOOKUP report as NF4FIFO and NF4SOCK; a second CREATE is NFS4ERR_EXIST, OPEN of one is NFS4ERR_SYMLINK, READ NFS4ERR_INVAL, and REMOVE removes it", Names("CREATE", "OPEN", "READ", "REMOVE"), Names("CREATE:NFS4ERR_EXIST", "OPEN:NFS4ERR_SYMLINK", "READ:NFS4ERR_INVAL"), CreateSpecialFilesAsync),
                Server("CreateDeviceWithoutPrivilege", "RFC 7530 13.1.4.1 and 16.4.4: a server that may not create devices answers CREATE of NF4CHR and NF4BLK with NFS4ERR_BADTYPE and creates nothing", Names("CREATE"), Names("CREATE:NFS4ERR_BADTYPE"), CreateDeviceWithoutPrivilegeAsync),
                Server("PutFhMalformedHandle", "RFC 7530 4.2.3 and 16.20.4: PUTFH of bytes that are not in the server's handle format is NFS4ERR_BADHANDLE, not NFS4ERR_STALE", Names("PUTFH"), Names("PUTFH:NFS4ERR_BADHANDLE"), PutFhMalformedHandleAsync),
            };
        }

        private static async Task GetAttrWriteOnlyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetAttr(Size, TimeAccessSet)).ConfigureAwait(false), nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_INVAL, "GETATTR of time_access_set");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.GetAttr(Size, TimeModifySet)).ConfigureAwait(false), nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_INVAL, "GETATTR of time_modify_set");
        }

        private static async Task ReadDirWriteOnlyAndMaxcountAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(server.HostPath("empty"));
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 4096U, 8192U, TimeAccessSet)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_INVAL, "READDIR of time_access_set");
            Nfs40Check.Fails(await client.SendAtAsync("empty", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 15U, 15U)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_TOOSMALL, "READDIR of an empty directory with maxcount 15");
            COMPOUND4res fits = await client.SendAtAsync("empty", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 16U, 16U)).ConfigureAwait(false);
            Nfs40Check.Ok(fits, "READDIR of an empty directory with maxcount 16");
            READDIR4resok listing = Nfs40Check.Last(fits).opreaddir!.resok4!;
            Nfs40Check.That(listing.reply!.entries is null && listing.reply.eof, "The empty directory lists no entries and eof.");
        }

        private static async Task AccessBitsPerTypeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res none = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(0U)).ConfigureAwait(false);
            Nfs40Check.Ok(none, "ACCESS with an empty request");
            Nfs40Check.That(Nfs40Check.Last(none).opaccess!.resok4!.supported == 0U, "An empty request supports nothing.");

            COMPOUND4res file = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(AccessAll)).ConfigureAwait(false);
            Nfs40Check.Ok(file, "ACCESS of every right on a file");
            Nfs40Check.That((Nfs40Check.Last(file).opaccess!.resok4!.supported & (AccessLookup | AccessDelete)) == 0U, "LOOKUP and DELETE have no meaning for a regular file.");

            COMPOUND4res directory = await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Access(AccessAll)).ConfigureAwait(false);
            Nfs40Check.Ok(directory, "ACCESS of every right on a directory");
            Nfs40Check.That((Nfs40Check.Last(directory).opaccess!.resok4!.supported & (AccessLookup | AccessDelete)) == (AccessLookup | AccessDelete), "LOOKUP and DELETE are supported for a directory.");
        }

        private static fattr4 BoolAttribute(int attribute, bool value)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(value ? 1U : 0U);
            return Nfs40Ops.Attributes(Nfs40Ops.Bitmap(attribute), writer.ToArray());
        }

        private static fattr4 BitmapAttribute(int attribute, uint word)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(1U);
            writer.WriteUInt32(word);
            return Nfs40Ops.Attributes(Nfs40Ops.Bitmap(attribute), writer.ToArray());
        }

        private static nfs_argop4 CreateWith(nfs_ftype4 type, string name, fattr4 attributes)
        {
            nfs_argop4 operation = Nfs40Ops.Create(type, name, null);
            operation.opcreate!.createattrs = attributes;
            return operation;
        }

        private static nfs_argop4 OpenUnchecked(ulong clientId, string owner, string name, fattr4 attributes)
        {
            openflag4 how = new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.UNCHECKED4, createattrs = attributes } };
            return Nfs40Ops.OpenWith(clientId, owner, 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, how, new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Nfs40Ops.Name(name) });
        }

        private static async Task SetAttrReadOnlyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, BitmapAttribute(SupportedAttrs, 1U))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_INVAL, "SETATTR of supported_attrs");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, BoolAttribute(LinkSupport, true))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_INVAL, "SETATTR of link_support");
        }

        private static async Task SetAttrModeChangesChangeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            COMPOUND4res result = await client.SendAtAsync(
                "file.txt",
                cancellationToken,
                Nfs40Ops.GetAttr(Change),
                Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.ModeAttribute(Convert.ToUInt32("740", 8))),
                Nfs40Ops.GetAttr(Change),
                Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.ModeAttribute(Convert.ToUInt32("741", 8))),
                Nfs40Ops.GetAttr(Change)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "GETATTR(change) and SETATTR(mode) in one COMPOUND");
            ulong first = Nfs40AttributeValues.Decode(result.resarray![2].opgetattr!.resok4!.obj_attributes!).Number(Change);
            ulong second = Nfs40AttributeValues.Decode(result.resarray[4].opgetattr!.resok4!.obj_attributes!).Number(Change);
            ulong third = Nfs40AttributeValues.Decode(result.resarray[6].opgetattr!.resok4!.obj_attributes!).Number(Change);
            Nfs40Check.That(first != second && second != third, "change differs after each SETATTR(mode): " + first + ", " + second + ", " + third + ".");
        }

        private static async Task CreateAttributesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), CreateWith(nfs_ftype4.NF4DIR, "readonly-attr", BoolAttribute(LinkSupport, true))).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_INVAL, "CREATE with link_support");
            Nfs40Check.That(!Directory.Exists(server.HostPath("readonly-attr")), "The rejected CREATE made no directory.");
            XdrWriter emptyAcl = new XdrWriter();
            emptyAcl.WriteUInt32(0U);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), CreateWith(nfs_ftype4.NF4DIR, "acl-attr", Nfs40Ops.Attributes(Nfs40Ops.Bitmap(Acl), emptyAcl.ToArray()))).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_ATTRNOTSUPP, "CREATE with acl on a host without ACLs");
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            fattr4 mode = Nfs40Ops.ModeAttribute(Convert.ToUInt32("700", 8));
            COMPOUND4res created = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), CreateWith(nfs_ftype4.NF4DIR, "with-mode", mode), Nfs40Ops.GetAttr(Mode)).ConfigureAwait(false);
            Nfs40Check.Ok(created, "CREATE with mode 0700");
            Nfs40Check.That(Nfs40AttributeComplianceCases.BitmapsEqual(created.resarray![1].opcreate!.resok4!.attrset, mode.attrmask), "attrset reports mode.");
            Nfs40Check.That((Nfs40AttributeValues.Decode(created.resarray[2].opgetattr!.resok4!.obj_attributes!).Number(Mode) & 0xFFFUL) == Convert.ToUInt64("700", 8), "The directory has mode 0700.");
        }

        private static async Task OpenUncheckedRecreateAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), OpenUnchecked(client.ClientId, "attrs-invalid", "invalid.txt", BoolAttribute(LinkSupport, true))).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_INVAL, "OPEN with link_support in createattrs");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), OpenUnchecked(client.ClientId, "attrs-first", "recreate.txt", Nfs40Ops.SizeAttribute(32UL))).ConfigureAwait(false), "OPEN creating recreate.txt with size 32");
            Nfs40Check.That(new FileInfo(server.HostPath("recreate.txt")).Length == 32L, "The new file has size 32.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), OpenUnchecked(client.ClientId, "attrs-second", "recreate.txt", Nfs40Ops.SizeAttribute(16UL))).ConfigureAwait(false), "UNCHECKED4 OPEN of the existing file with size 16");
            Nfs40Check.That(new FileInfo(server.HostPath("recreate.txt")).Length == 32L, "createattrs other than size 0 are ignored for an existing file.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), OpenUnchecked(client.ClientId, "attrs-third", "recreate.txt", Nfs40Ops.SizeAttribute(0UL))).ConfigureAwait(false), "UNCHECKED4 OPEN of the existing file with size 0");
            Nfs40Check.That(new FileInfo(server.HostPath("recreate.txt")).Length == 0L, "size 0 truncates the existing file.");
        }

        private static async Task LinkSymbolicLinkAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("symlink", "file.txt")).ConfigureAwait(false), "CREATE symlink");
            COMPOUND4res linked = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("symlink"), Nfs40Ops.SaveFh(), Nfs40Ops.PutRootFh(), Nfs40Ops.Link("symlink2"), Nfs40Ops.Lookup("symlink2"), Nfs40Ops.GetAttr(Type, NumLinks)).ConfigureAwait(false);
            Nfs40Check.Ok(linked, "LINK symlink2 to the symbolic link");
            Nfs40AttributeValues values = Nfs40AttributeValues.Decode(Nfs40Check.Last(linked).opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(values.Number(Type) == (ulong)nfs_ftype4.NF4LNK, "The new name is the symbolic link, not its target.");
            Nfs40Check.That(values.Number(NumLinks) == 2UL, "numlinks of the symbolic link is 2, got " + values.Number(NumLinks) + ".");
        }

        private static async Task LookupUnsearchableDirectoryAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            {
                return;
            }

            string locked = server.HostPath("locked");
            Directory.CreateDirectory(Path.Combine(locked, "inner"));
            File.SetUnixFileMode(locked, UnixFileMode.None);
            try
            {
                Nfs40Check.Fails(await client.SendAtAsync("locked", cancellationToken, Nfs40Ops.Lookup("inner")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_ACCESS, "LOOKUP in a directory with mode 000");
                Nfs40Check.Fails(await client.SendAtAsync("locked", cancellationToken, Nfs40Ops.Lookup("missing")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_ACCESS, "LOOKUP of a missing name in a directory with mode 000");
            }
            finally
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Lookup("missing")).ConfigureAwait(false), nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOENT, "LOOKUP of a missing name in a searchable directory");
        }

        private static async Task CreateSpecialFilesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            await CheckSpecialFileAsync(server, client, nfs_ftype4.NF4FIFO, "pipe", cancellationToken).ConfigureAwait(false);

            // The export path is longer than sun_path on many hosts, so the socket is also made relative to its directory.
            string longName = "socket-" + new string('s', 120);
            await CheckSpecialFileAsync(server, client, nfs_ftype4.NF4SOCK, "socket", cancellationToken).ConfigureAwait(false);
            // Each OPEN uses its own open-owner at seqid 0: the failed OPEN advances the owner seqid (RFC 7530 9.1.7).
            await CheckSpecialFileAsync(server, client, nfs_ftype4.NF4SOCK, longName, cancellationToken).ConfigureAwait(false);
        }

        private static async Task CheckSpecialFileAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, nfs_ftype4 type, string name, CancellationToken cancellationToken)
        {
            fattr4 mode = Nfs40Ops.ModeAttribute(Convert.ToUInt32("640", 8));
            COMPOUND4res created = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), CreateWith(type, name, mode), Nfs40Ops.GetAttr(Type, Mode)).ConfigureAwait(false);
            Nfs40Check.Ok(created, "CREATE " + type + " " + name);
            Nfs40AttributeValues values = Nfs40AttributeValues.Decode(created.resarray![2].opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(values.Number(Type) == (ulong)type, "The new object has type " + type + ", got " + values.Number(Type) + ".");
            Nfs40Check.That((values.Number(Mode) & 0xFFFUL) == Convert.ToUInt64("640", 8), "The createattrs mode 0640 is set.");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(type, name, null)).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_EXIST, "a second CREATE of " + name);

            COMPOUND4res looked = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(name), Nfs40Ops.GetAttr(Type)).ConfigureAwait(false);
            Nfs40Check.Ok(looked, "LOOKUP " + name);
            Nfs40Check.That(Nfs40AttributeValues.Decode(Nfs40Check.Last(looked).opgetattr!.resok4!.obj_attributes!).Number(Type) == (ulong)type, "LOOKUP reports type " + type + ".");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), OpenUnchecked(client.ClientId, "special-" + name, name, Nfs40Ops.EmptyAttributes())).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_SYMLINK, "OPEN of " + name);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(name), Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 0UL, 16U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_INVAL, "READ of " + name);

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Remove(name)).ConfigureAwait(false), "REMOVE " + name);
            Nfs40Check.That(!File.Exists(server.HostPath(name)), name + " is gone after REMOVE.");
        }

        private static async Task CreateDeviceWithoutPrivilegeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            {
                return;
            }

            foreach (nfs_ftype4 type in new[] { nfs_ftype4.NF4CHR, nfs_ftype4.NF4BLK })
            {
                Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(type, "device", null)).ConfigureAwait(false), nfs_opnum4.OP_CREATE, nfsstat4.NFS4ERR_BADTYPE, "CREATE " + type + " without privilege");
                Nfs40Check.That(!File.Exists(server.HostPath("device")), "The refused CREATE made nothing.");
            }
        }

        private static async Task PutFhMalformedHandleAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(new byte[] { 0x61, 0x62, 0x63 })).ConfigureAwait(false), nfs_opnum4.OP_PUTFH, nfsstat4.NFS4ERR_BADHANDLE, "PUTFH of the 3-byte handle 'abc'");
        }
    }
}
