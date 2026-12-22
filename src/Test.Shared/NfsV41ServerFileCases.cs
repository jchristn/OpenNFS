namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Wire cases for the NFSv4.1 filehandle, namespace, attribute and I/O operations on the server-owned host
    /// (RFC 8881 Sections 15, 16.2.3.1.1 and 18), normal and error paths.
    /// </summary>
    internal static class NfsV41ServerFileCases
    {
        private const uint FileTypeAttribute = 1;
        private const uint SizeAttributeNumber = 4;
        private const uint AccessRead = 0x01;
        private const uint AccessLookup = 0x02;
        private const uint AccessModify = 0x04;
        private const uint AccessExtend = 0x08;
        private const uint AccessDelete = 0x10;
        private const uint AccessExecute = 0x20;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                Create("Nfs41FilePutFhBadHandle", "RFC 8881 18.19.3: PUTFH of an empty filehandle is NFS4ERR_BADHANDLE and of one the server never issued NFS4ERR_BADHANDLE or NFS4ERR_STALE", PutFhBadHandleAsync),
                Create("Nfs41FileNoFileHandle", "RFC 8881 15.1.2.8: GETFH, SAVEFH, GETATTR and LOOKUP without a current filehandle and RESTOREFH without a saved one are NFS4ERR_NOFILEHANDLE", NoFileHandleAsync),
                Create("Nfs41FileSaveRestore", "RFC 8881 18.28, 18.27: SAVEFH and RESTOREFH return to the saved filehandle", SaveRestoreAsync),
                Create("Nfs41FileLookupErrors", "RFC 8881 18.13.3: LOOKUP of a missing name is NFS4ERR_NOENT, from a file NFS4ERR_NOTDIR, from a symbolic link NFS4ERR_SYMLINK, with an empty name NFS4ERR_INVAL, a too long name NFS4ERR_NAMETOOLONG, and '..' (no special meaning in NFSv4.1) NFS4ERR_NOENT", LookupErrorsAsync),
                Create("Nfs41FileLookupParent", "RFC 8881 18.14.3: LOOKUPP returns the parent directory and is NFS4ERR_NOENT at the export root and NFS4ERR_NOTDIR from a file", LookupParentAsync),
                Create("Nfs41FileCreate", "RFC 8881 18.4.3: CREATE makes a directory and sets the current filehandle to it; an existing name is NFS4ERR_EXIST, NF4REG is NFS4ERR_BADTYPE, and a file as the current filehandle is NFS4ERR_NOTDIR", CreateAsync),
                Create("Nfs41FileRemove", "RFC 8881 18.25.3: REMOVE deletes a file; a missing name is NFS4ERR_NOENT and a non-empty directory NFS4ERR_NOTEMPTY", RemoveAsync),
                Create("Nfs41FileRename", "RFC 8881 18.26.3: RENAME moves a file; without a saved filehandle it is NFS4ERR_NOFILEHANDLE, a missing source NFS4ERR_NOENT, a file over a directory NFS4ERR_EXIST, a directory into itself NFS4ERR_INVAL, and a rename onto itself succeeds", RenameAsync),
                Create("Nfs41FileLink", "RFC 8881 18.9.3: LINK makes a hard link; an existing name is NFS4ERR_EXIST and a directory source NFS4ERR_ISDIR", LinkAsync),
                Create("Nfs41FileReadDirectory", "RFC 8881 18.23.3: READDIR lists entries without '.' and '..'; cookies 1 and 2 are NFS4ERR_BAD_COOKIE, a file is NFS4ERR_NOTDIR, and a maxcount too small for one entry is NFS4ERR_TOOSMALL", ReadDirectoryAsync),
                Create("Nfs41FileGetAttrBitmap", "RFC 8881 18.7.3: GETATTR returns only supported attributes and reports exactly the ones returned", GetAttrBitmapAsync),
                Create("Nfs41FileSetAttr", "RFC 8881 18.30.3: SETATTR of size truncates and of mode changes the mode, reporting attrsset; a read-only attribute is NFS4ERR_INVAL", SetAttrAsync),
                Create("Nfs41FileAccess", "RFC 8881 18.1.3: ACCESS reports the supported bits and grants read, modify, extend and delete on a file and lookup on a directory", AccessAsync),
                Create("Nfs41FileIoWrongType", "RFC 8881 18.22.3, 18.32.3: READ and WRITE of a directory are NFS4ERR_ISDIR and of a symbolic link NFS4ERR_SYMLINK", IoWrongTypeAsync),
                Create("Nfs41FileReadOnlyExport", "RFC 8881 15.1.4.7: CREATE, REMOVE, WRITE and OPEN for write on a read-only export are NFS4ERR_ROFS", ReadOnlyExportAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: NfsV41ServerSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: body);
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static byte[] HandleAt(COMPOUND4res result, int index)
        {
            return result.resarray![index].opgetfh!.resok4!.@object!.Value!;
        }

        private static uint[] Words(params uint[] attributes)
        {
            uint[] words = new uint[3];
            for (int index = 0; index < attributes.Length; index++)
            {
                words[attributes[index] / 32] |= 1U << (int)(attributes[index] % 32);
            }

            return words;
        }

        private static async Task PutFhBadHandleAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-putfh", cancellationToken).ConfigureAwait(false);
            COMPOUND4res empty = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(Array.Empty<byte>())).ConfigureAwait(false);
            Nfs41WireAssert.Final(empty, nfsstat4.NFS4ERR_BADHANDLE, "PUTFH of an empty handle");
            COMPOUND4res unknown = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(Encoding.ASCII.GetBytes("not-a-handle"))).ConfigureAwait(false);
            Nfs41WireAssert.True(
                Nfs41WireTestClient.StatusOf(unknown.resarray![1]) is nfsstat4.NFS4ERR_BADHANDLE or nfsstat4.NFS4ERR_STALE,
                "PUTFH of a handle the server never issued must be NFS4ERR_BADHANDLE or NFS4ERR_STALE.");
        }

        private static async Task NoFileHandleAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-nofh", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "SAVEFH");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.GetAttr(Words(FileTypeAttribute))).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "GETATTR");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.Lookup("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "LOOKUP");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "RESTOREFH without SAVEFH");
        }

        private static async Task SaveRestoreAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("saved.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-saverestore", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.Lookup("saved.txt"),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SAVEFH, LOOKUP, RESTOREFH");
            byte[] root = HandleAt(result, 2);
            Nfs41WireAssert.True(!HandleAt(result, 5).SequenceEqual(root), "LOOKUP must change the current filehandle.");
            Nfs41WireAssert.True(HandleAt(result, 7).SequenceEqual(root), "RESTOREFH must restore the saved root filehandle.");
        }

        private static async Task LookupErrorsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("plain.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-lookup", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("absent")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "LOOKUP of a missing name");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("plain.txt"), Nfs41WireOps.Lookup("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LOOKUP from a file");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(string.Empty)).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOOKUP of an empty name");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(new string('n', 256))).ConfigureAwait(false), nfsstat4.NFS4ERR_NAMETOOLONG, "LOOKUP of a 256-byte name");
            // RFC 8881 12.2 (line "NFSv4.1 assigns no special semantics to the names . and .."): there is no such entry.
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("..")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "LOOKUP of '..'");

            COMPOUND4res link = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("tolink", "plain.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(link, nfsstat4.NFS4_OK, "CREATE symbolic link");
            COMPOUND4res fromLink = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(HandleAt(link, 3)), Nfs41WireOps.Lookup("x")).ConfigureAwait(false);
            Nfs41WireAssert.Final(fromLink, nfsstat4.NFS4ERR_SYMLINK, "LOOKUP from a symbolic link");
        }

        private static async Task LookupParentAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            Directory.CreateDirectory(server.ExportPath("child"));
            File.WriteAllText(server.ExportPath("leaf.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-lookupp", cancellationToken).ConfigureAwait(false);
            COMPOUND4res parent = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.Lookup("child"),
                Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(parent, nfsstat4.NFS4_OK, "LOOKUPP from a child directory");
            Nfs41WireAssert.True(HandleAt(parent, 2).SequenceEqual(HandleAt(parent, 5)), "LOOKUPP must return the root filehandle.");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "LOOKUPP at the export root");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("leaf.txt"), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from a file");
        }

        private static async Task CreateAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("afile.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-create", cancellationToken).ConfigureAwait(false);
            COMPOUND4res created = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh(), Nfs41WireOps.CreateDirectory("newdir"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE directory");
            Nfs41WireAssert.True(Directory.Exists(server.ExportPath("newdir")), "CREATE must make the directory.");
            Nfs41WireAssert.True(!HandleAt(created, 2).SequenceEqual(HandleAt(created, 4)), "CREATE must set the current filehandle to the new directory.");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("newdir")).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "CREATE of an existing name");

            nfs_argop4 regular = Nfs41WireOps.CreateDirectory("regular");
            regular.opcreate!.objtype = new createtype4 { type = nfs_ftype4.NF4REG };
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), regular).ConfigureAwait(false), nfsstat4.NFS4ERR_BADTYPE, "CREATE of NF4REG");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("afile.txt"), Nfs41WireOps.CreateDirectory("sub")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "CREATE in a file");
        }

        private static async Task RemoveAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("gone.txt"), "x");
            Directory.CreateDirectory(server.ExportPath("full"));
            File.WriteAllText(server.ExportPath(Path.Combine("full", "inner.txt")), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-remove", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("gone.txt")).ConfigureAwait(false), nfsstat4.NFS4_OK, "REMOVE of a file");
            Nfs41WireAssert.True(!File.Exists(server.ExportPath("gone.txt")), "REMOVE must delete the file.");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("gone.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "REMOVE of a missing name");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("full")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTEMPTY, "REMOVE of a non-empty directory");
        }

        private static async Task RenameAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("from.txt"), "x");
            Directory.CreateDirectory(server.ExportPath("adir"));
            File.WriteAllText(server.ExportPath(Path.Combine("adir", "keep.txt")), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-rename", cancellationToken).ConfigureAwait(false);

            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Rename("from.txt", "to.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOFILEHANDLE, "RENAME without a saved filehandle");
            COMPOUND4res moved = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("from.txt", "to.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(moved, nfsstat4.NFS4_OK, "RENAME");
            Nfs41WireAssert.True(File.Exists(server.ExportPath("to.txt")) && !File.Exists(server.ExportPath("from.txt")), "RENAME must move the file.");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("from.txt", "again.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "RENAME of a missing source");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("to.txt", "adir")).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "RENAME of a file over a directory");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Lookup("adir"), Nfs41WireOps.Rename("adir", "inside")).ConfigureAwait(false),
                nfsstat4.NFS4ERR_INVAL,
                "RENAME of a directory into itself");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("to.txt", "to.txt")).ConfigureAwait(false), nfsstat4.NFS4_OK, "RENAME onto itself");
            Nfs41WireAssert.True(File.Exists(server.ExportPath("to.txt")), "RENAME onto itself must leave the file in place.");
        }

        private static async Task LinkAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("source.txt"), "linked");
            File.WriteAllText(server.ExportPath("taken.txt"), "x");
            Directory.CreateDirectory(server.ExportPath("dsource"));
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-link", cancellationToken).ConfigureAwait(false);
            COMPOUND4res linked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("source.txt"), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutRootFh(), Nfs41WireOps.Link("copy.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(linked, nfsstat4.NFS4_OK, "LINK");
            Nfs41WireAssert.True(File.ReadAllText(server.ExportPath("copy.txt")) == "linked", "LINK must make a second name for the file.");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("source.txt"), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutRootFh(), Nfs41WireOps.Link("taken.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "LINK to an existing name");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("dsource"), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutRootFh(), Nfs41WireOps.Link("dlink")).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "LINK of a directory");
        }

        private static async Task ReadDirectoryAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("one.txt"), "1");
            File.WriteAllText(server.ExportPath("two.txt"), "2");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-readdir", cancellationToken).ConfigureAwait(false);
            COMPOUND4res listed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReadDirectory(0, new byte[8], 8192, Words(FileTypeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.Final(listed, nfsstat4.NFS4_OK, "READDIR");
            READDIR4resok resok = listed.resarray![2].opreaddir!.resok4!;
            List<string> names = new List<string>();
            for (entry4? entry = resok.reply!.entries; entry is not null; entry = entry.nextentry)
            {
                names.Add(Encoding.UTF8.GetString(entry.name!.Value!.Value!.Value!));
                Nfs41WireAssert.True(entry.cookie!.Value > 2UL, "READDIR cookies 0, 1 and 2 are reserved (RFC 8881 18.23.3), got " + entry.cookie.Value + ".");
            }

            Nfs41WireAssert.True(resok.reply.eof, "READDIR of a small directory must reach eof.");
            Nfs41WireAssert.True(names.Contains("one.txt") && names.Contains("two.txt") && !names.Contains(".") && !names.Contains(".."), "READDIR must list the entries and not '.' or '..': " + string.Join(", ", names) + ".");

            byte[] verifier = resok.cookieverf!.Value!;
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReadDirectory(1, verifier, 8192, Words(FileTypeAttribute))).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_COOKIE, "READDIR with cookie 1");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReadDirectory(2, verifier, 8192, Words(FileTypeAttribute))).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_COOKIE, "READDIR with cookie 2");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("one.txt"), Nfs41WireOps.ReadDirectory(0, new byte[8], 8192, Words(FileTypeAttribute))).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "READDIR of a file");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReadDirectory(0, new byte[8], 20, Words(FileTypeAttribute))).ConfigureAwait(false), nfsstat4.NFS4ERR_TOOSMALL, "READDIR with maxcount 20");
        }

        private static async Task GetAttrBitmapAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("attrs.txt"), "12345");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-getattr", cancellationToken).ConfigureAwait(false);

            // Attribute 63 (layout_hint) is a pNFS attribute this server does not support.
            uint[] requested = Words(FileTypeAttribute, SizeAttributeNumber, 63);
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("attrs.txt"), Nfs41WireOps.GetAttr(requested)).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR");
            fattr4 attributes = result.resarray![3].opgetattr!.resok4!.obj_attributes!;
            uint[] mask = attributes.attrmask!.Value!;
            Nfs41WireAssert.True(mask.Length >= 1 && (mask[0] & (1U << 1)) != 0 && (mask[0] & (1U << 4)) != 0, "GETATTR must return type and size.");
            Nfs41WireAssert.True(mask.Length < 2 || (mask[1] & (1U << 31)) == 0, "GETATTR must not report the unsupported layout_hint attribute.");
            byte[] values = attributes.attr_vals!.Value!;
            Nfs41WireAssert.True(values.Length == 12, "type (4 bytes) and size (8 bytes) must be the only values, got " + values.Length + " bytes.");
            uint type = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(values.AsSpan(0, 4));
            ulong size = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(values.AsSpan(4, 8));
            Nfs41WireAssert.True(type == (uint)nfs_ftype4.NF4REG && size == 5UL, "GETATTR must report NF4REG and size 5, got type " + type + " and size " + size + ".");
        }

        private static async Task SetAttrAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("set.txt"), "0123456789");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-setattr", cancellationToken).ConfigureAwait(false);
            COMPOUND4res truncated = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("set.txt"), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), Nfs41WireOps.SizeAttribute(4))).ConfigureAwait(false);
            Nfs41WireAssert.Final(truncated, nfsstat4.NFS4_OK, "SETATTR size");
            uint[] set = truncated.resarray![3].opsetattr!.attrsset!.Value!;
            Nfs41WireAssert.True(set.Length >= 1 && (set[0] & (1U << 4)) != 0, "SETATTR must report size in attrsset.");
            Nfs41WireAssert.True(new FileInfo(server.ExportPath("set.txt")).Length == 4, "SETATTR size must truncate the file.");

            if (!OperatingSystem.IsWindows())
            {
                COMPOUND4res moded = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("set.txt"), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), Nfs41WireOps.ModeAttribute(0x1A0))).ConfigureAwait(false);
                Nfs41WireAssert.Final(moded, nfsstat4.NFS4_OK, "SETATTR mode");
                UnixFileMode mode = File.GetUnixFileMode(server.ExportPath("set.txt"));
                Nfs41WireAssert.True(mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead), "SETATTR mode 0640 must reach the file, got " + mode + ".");
            }

            byte[] typeValue = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(typeValue, (uint)nfs_ftype4.NF4DIR);
            fattr4 readOnly = new fattr4 { attrmask = new bitmap4 { Value = Words(FileTypeAttribute) }, attr_vals = new attrlist4 { Value = typeValue } };
            COMPOUND4res refused = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("set.txt"), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), readOnly)).ConfigureAwait(false);
            Nfs41WireAssert.Final(refused, nfsstat4.NFS4ERR_INVAL, "SETATTR of the read-only type attribute");
        }

        private static async Task AccessAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("acc.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-access", cancellationToken).ConfigureAwait(false);
            uint all = AccessRead | AccessLookup | AccessModify | AccessExtend | AccessDelete | AccessExecute;
            COMPOUND4res file = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("acc.txt"), Nfs41WireOps.Access(all)).ConfigureAwait(false);
            Nfs41WireAssert.Final(file, nfsstat4.NFS4_OK, "ACCESS on a file");
            ACCESS4resok fileAccess = file.resarray![3].opaccess!.resok4!;
            Nfs41WireAssert.True((fileAccess.supported & ~all) == 0 && (fileAccess.access & ~fileAccess.supported) == 0, "ACCESS must grant only supported bits that were asked for (RFC 8881 18.1.3).");
            uint fileWanted = AccessRead | AccessModify | AccessExtend;
            Nfs41WireAssert.True((fileAccess.access & fileWanted) == fileWanted, "The owner must get read, modify and extend on its file, got 0x" + fileAccess.access.ToString("x", System.Globalization.CultureInfo.InvariantCulture) + ".");

            COMPOUND4res directory = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Access(AccessLookup | AccessRead)).ConfigureAwait(false);
            Nfs41WireAssert.Final(directory, nfsstat4.NFS4_OK, "ACCESS on a directory");
            Nfs41WireAssert.True((directory.resarray![2].opaccess!.resok4!.access & AccessLookup) != 0, "ACCESS must grant lookup on the export root.");
        }

        private static async Task IoWrongTypeAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("target.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-iotype", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, 10)).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "READ of a directory");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "WRITE of a directory");
            COMPOUND4res link = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("iolink", "target.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            byte[] linkHandle = HandleAt(link, 3);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(linkHandle), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, 10)).ConfigureAwait(false), nfsstat4.NFS4ERR_SYMLINK, "READ of a symbolic link");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(linkHandle), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_SYMLINK, "WRITE of a symbolic link");
        }

        private static async Task ReadOnlyExportAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(90), TimeSpan.Zero, readOnly: true);
            File.WriteAllText(server.ExportPath("ro.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "file-rofs", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("nope")).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "CREATE");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("ro.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "REMOVE");
            Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("ro.txt"), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "WRITE");
            COMPOUND4res open = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Open("ro.txt", Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, new byte[] { 1 }, false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Final(open, nfsstat4.NFS4ERR_ROFS, "OPEN for write");
            COMPOUND4res read = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("ro.txt"), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, 10)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ on a read-only export");
        }
    }
}
