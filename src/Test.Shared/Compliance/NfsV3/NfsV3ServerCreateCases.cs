namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for CREATE, MKDIR, SYMLINK and MKNOD (RFC 1813 3.3.8 to 3.3.11).
    /// </summary>
    internal static class NfsV3ServerCreateCases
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
                ComplianceCases.Server(Protocol, "CreateReturnsHandleAttributesAndDirWcc", "RFC 1813 3.3.8: CREATE UNCHECKED and GUARDED return the new handle, its attributes and dir_wcc; UNCHECKED of an existing file succeeds", new[] { "CREATE" }, CreateAsync),
                ComplianceCases.Server(Protocol, "CreateGuardedExistingIsExist", "RFC 1813 3.3.8: CREATE GUARDED of an existing name is NFS3ERR_EXIST", new[] { "CREATE" }, CreateGuardedExistAsync, new[] { "CREATE:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "CreateExclusiveIsIdempotentPerVerifier", "RFC 1813 3.3.8: CREATE EXCLUSIVE retried with the same verifier succeeds on the same object; another verifier is NFS3ERR_EXIST", new[] { "CREATE" }, CreateExclusiveAsync, new[] { "CREATE:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "CreateInFileIsNotDir", "RFC 1813 3.3.8: CREATE with a regular file as the directory is NFS3ERR_NOTDIR", new[] { "CREATE" }, CreateNotDirAsync, new[] { "CREATE:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "CreateLongNameIsNameTooLong", "RFC 1813 3.3.8: CREATE of a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "CREATE" }, CreateNameTooLongAsync, new[] { "CREATE:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "CreateOnReadOnlyExportIsRofs", "RFC 1813 3.3.8: CREATE on a read-only export is NFS3ERR_ROFS", new[] { "CREATE" }, CreateReadOnlyAsync, new[] { "CREATE:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "CreateInUnwritableDirectoryIsAcces", "RFC 1813 3.3.8: CREATE in a directory the server process cannot write is NFS3ERR_ACCES", new[] { "CREATE" }, CreateAccessDeniedAsync, new[] { "CREATE:NFS3ERR_ACCES" }, skipReason: V3Platform.PermissionSkipReason),
                ComplianceCases.Server(Protocol, "MkDirReturnsHandleAttributesAndDirWcc", "RFC 1813 3.3.9: MKDIR returns the new directory handle, NF3DIR attributes and dir_wcc", new[] { "MKDIR" }, MkDirAsync),
                ComplianceCases.Server(Protocol, "MkDirExistingIsExist", "RFC 1813 3.3.9: MKDIR of an existing name is NFS3ERR_EXIST", new[] { "MKDIR" }, MkDirExistAsync, new[] { "MKDIR:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "MkDirInFileIsNotDir", "RFC 1813 3.3.9: MKDIR with a regular file as the parent is NFS3ERR_NOTDIR", new[] { "MKDIR" }, MkDirNotDirAsync, new[] { "MKDIR:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "MkDirLongNameIsNameTooLong", "RFC 1813 3.3.9: MKDIR of a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "MKDIR" }, MkDirNameTooLongAsync, new[] { "MKDIR:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "MkDirOnReadOnlyExportIsRofs", "RFC 1813 3.3.9: MKDIR on a read-only export is NFS3ERR_ROFS", new[] { "MKDIR" }, MkDirReadOnlyAsync, new[] { "MKDIR:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "SymLinkReturnsHandleAttributesAndDirWcc", "RFC 1813 3.3.10: SYMLINK returns the new link handle, NF3LNK attributes and dir_wcc", new[] { "SYMLINK" }, SymLinkAsync),
                ComplianceCases.Server(Protocol, "SymLinkExistingIsExist", "RFC 1813 3.3.10: SYMLINK over an existing name is NFS3ERR_EXIST", new[] { "SYMLINK" }, SymLinkExistAsync, new[] { "SYMLINK:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "SymLinkInFileIsNotDir", "RFC 1813 3.3.10: SYMLINK with a regular file as the parent is NFS3ERR_NOTDIR", new[] { "SYMLINK" }, SymLinkNotDirAsync, new[] { "SYMLINK:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "SymLinkOnReadOnlyExportIsRofs", "RFC 1813 3.3.10: SYMLINK on a read-only export is NFS3ERR_ROFS", new[] { "SYMLINK" }, SymLinkReadOnlyAsync, new[] { "SYMLINK:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "MkNodRegularDirectoryOrLinkIsBadType", "RFC 1813 3.3.11: MKNOD of NF3REG, NF3DIR or NF3LNK is NFS3ERR_BADTYPE", new[] { "MKNOD" }, MkNodBadTypeAsync, new[] { "MKNOD:NFS3ERR_BADTYPE" }),
                ComplianceCases.Server(Protocol, "MkNodSpecialFileIsNotSupp", "RFC 1813 3.3.11: a server that does not create special files answers MKNOD of NF3CHR, NF3BLK, NF3SOCK and NF3FIFO with NFS3ERR_NOTSUPP", new[] { "MKNOD" }, MkNodNotSuppAsync, new[] { "MKNOD:NFS3ERR_NOTSUPP" }),
                ComplianceCases.Server(Protocol, "MkNodExistingIsExist", "RFC 1813 3.3.11: MKNOD over an existing name is NFS3ERR_EXIST", new[] { "MKNOD" }, MkNodExistAsync, new[] { "MKNOD:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "MkNodOnReadOnlyExportIsRofs", "RFC 1813 3.3.11: MKNOD on a read-only export is NFS3ERR_ROFS", new[] { "MKNOD" }, MkNodReadOnlyAsync, new[] { "MKNOD:NFS3ERR_ROFS" }),
            };
        }

        private static async Task<byte[]> ReadOnlyRootAsync(V3ComplianceServer server, CancellationToken cancellationToken)
        {
            return await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, cancellationToken).ConfigureAwait(false);
        }

        private static string LongName()
        {
            return new string('x', 256);
        }

        private static Task CreateAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    CREATE3res guarded = await V3Nfs.CreateAsync(nfs, root, "new.txt", createmode3.GUARDED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(guarded.status, nfsstat3.NFS3_OK, "CREATE GUARDED");
                    byte[] handle = V3Expect.PostOpHandle(guarded.resok?.obj, "CREATE");
                    V3Expect.PostOp(guarded.resok!.obj_attributes, ftype3.NF3REG, "CREATE obj_attributes");
                    V3Expect.Wcc(guarded.resok.dir_wcc, ftype3.NF3DIR, "CREATE dir_wcc");
                    V3Expect.True(guarded.resok.obj_attributes!.attributes!.size!.Value!.Value == 0, "CREATE makes an empty file.");
                    V3Expect.True(File.Exists(Path.Combine(server.ExportDirectory, "new.txt")), "CREATE must create the file.");

                    _ = await V3Nfs.WriteAsync(nfs, handle, 0, new byte[] { 1, 2 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                    CREATE3res unchecked3 = await V3Nfs.CreateAsync(nfs, root, "new.txt", createmode3.UNCHECKED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(unchecked3.status, nfsstat3.NFS3_OK, "CREATE UNCHECKED of an existing file");
                    V3Expect.PostOpHandle(unchecked3.resok?.obj, "CREATE UNCHECKED");
                },
                cancellationToken);
        }

        private static Task CreateGuardedExistAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    File.WriteAllText(Path.Combine(server.ExportDirectory, "taken"), "x");
                    CREATE3res result = await V3Nfs.CreateAsync(nfs, root, "taken", createmode3.GUARDED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_EXIST, "CREATE GUARDED of an existing name");
                    V3Expect.True(File.ReadAllText(Path.Combine(server.ExportDirectory, "taken")) == "x", "A refused CREATE must not truncate the file.");
                },
                cancellationToken);
        }

        private static Task CreateExclusiveAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] verifier = V3Xdr.Verifier(0x5A);
                    CREATE3res first = await V3Nfs.CreateAsync(nfs, root, "excl", createmode3.EXCLUSIVE, verifier, ct).ConfigureAwait(false);
                    V3Expect.Status(first.status, nfsstat3.NFS3_OK, "CREATE EXCLUSIVE");
                    byte[] firstHandle = first.resok?.obj?.handle_follows == true ? first.resok.obj.handle!.data! : await V3Nfs.LookupHandleAsync(nfs, root, "excl", ct).ConfigureAwait(false);

                    CREATE3res retry = await V3Nfs.CreateAsync(nfs, root, "excl", createmode3.EXCLUSIVE, verifier, ct).ConfigureAwait(false);
                    V3Expect.Status(retry.status, nfsstat3.NFS3_OK, "CREATE EXCLUSIVE retried with the same verifier");
                    byte[] retryHandle = retry.resok?.obj?.handle_follows == true ? retry.resok.obj.handle!.data! : await V3Nfs.LookupHandleAsync(nfs, root, "excl", ct).ConfigureAwait(false);
                    V3Expect.True(retryHandle.SequenceEqual(firstHandle), "CREATE EXCLUSIVE retry must return the same object.");

                    CREATE3res other = await V3Nfs.CreateAsync(nfs, root, "excl", createmode3.EXCLUSIVE, V3Xdr.Verifier(0x11), ct).ConfigureAwait(false);
                    V3Expect.Status(other.status, nfsstat3.NFS3ERR_EXIST, "CREATE EXCLUSIVE with a different verifier");
                },
                cancellationToken);
        }

        private static Task CreateNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    CREATE3res result = await V3Nfs.CreateAsync(nfs, file, "child", createmode3.GUARDED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "CREATE in a regular file");
                },
                cancellationToken);
        }

        private static Task CreateNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    CREATE3res result = await V3Nfs.CreateAsync(nfs, root, LongName(), createmode3.GUARDED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "CREATE of a 256-byte name");
                },
                cancellationToken);
        }

        private static Task CreateReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await ReadOnlyRootAsync(server, ct).ConfigureAwait(false);
                    CREATE3res result = await V3Nfs.CreateAsync(nfs, readOnlyRoot, "nope", createmode3.GUARDED, null, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "CREATE on a read-only export");
                    V3Expect.True(!File.Exists(Path.Combine(server.ReadOnlyDirectory, "nope")), "A refused CREATE must not create the file.");
                },
                cancellationToken);
        }

        private static Task CreateAccessDeniedAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] locked = await V3Nfs.MakeDirectoryAsync(nfs, root, "locked", ct).ConfigureAwait(false);
                    string path = Path.Combine(server.ExportDirectory, "locked");
                    V3Platform.SetMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                    try
                    {
                        CREATE3res result = await V3Nfs.CreateAsync(nfs, locked, "inside", createmode3.GUARDED, null, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3ERR_ACCES, "CREATE in a mode 0500 directory");
                    }
                    finally
                    {
                        V3Platform.SetMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }
                },
                cancellationToken);
        }

        private static Task MkDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    MKDIR3res result = await V3Nfs.MkDirAsync(nfs, root, "dir", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "MKDIR");
                    V3Expect.PostOpHandle(result.resok?.obj, "MKDIR");
                    V3Expect.PostOp(result.resok!.obj_attributes, ftype3.NF3DIR, "MKDIR obj_attributes");
                    V3Expect.Wcc(result.resok.dir_wcc, ftype3.NF3DIR, "MKDIR dir_wcc");
                    V3Expect.True(Directory.Exists(Path.Combine(server.ExportDirectory, "dir")), "MKDIR must create the directory.");
                },
                cancellationToken);
        }

        private static Task MkDirExistAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.MakeDirectoryAsync(nfs, root, "twice", ct).ConfigureAwait(false);
                    MKDIR3res result = await V3Nfs.MkDirAsync(nfs, root, "twice", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_EXIST, "MKDIR of an existing name");
                },
                cancellationToken);
        }

        private static Task MkDirNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    MKDIR3res result = await V3Nfs.MkDirAsync(nfs, file, "d", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "MKDIR in a regular file");
                },
                cancellationToken);
        }

        private static Task MkDirNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    MKDIR3res result = await V3Nfs.MkDirAsync(nfs, root, LongName(), ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "MKDIR of a 256-byte name");
                },
                cancellationToken);
        }

        private static Task MkDirReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await ReadOnlyRootAsync(server, ct).ConfigureAwait(false);
                    MKDIR3res result = await V3Nfs.MkDirAsync(nfs, readOnlyRoot, "nope", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "MKDIR on a read-only export");
                },
                cancellationToken);
        }

        private static Task SymLinkAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    SYMLINK3res result = await V3Nfs.SymLinkAsync(nfs, root, "sl", "some/target", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "SYMLINK");
                    V3Expect.PostOpHandle(result.resok?.obj, "SYMLINK");
                    V3Expect.PostOp(result.resok!.obj_attributes, ftype3.NF3LNK, "SYMLINK obj_attributes");
                    V3Expect.Wcc(result.resok.dir_wcc, ftype3.NF3DIR, "SYMLINK dir_wcc");
                },
                cancellationToken);
        }

        private static Task SymLinkExistAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "occupied", ct).ConfigureAwait(false);
                    SYMLINK3res result = await V3Nfs.SymLinkAsync(nfs, root, "occupied", "t", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_EXIST, "SYMLINK over an existing name");
                },
                cancellationToken);
        }

        private static Task SymLinkNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    SYMLINK3res result = await V3Nfs.SymLinkAsync(nfs, file, "l", "t", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "SYMLINK in a regular file");
                },
                cancellationToken);
        }

        private static Task SymLinkReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await ReadOnlyRootAsync(server, ct).ConfigureAwait(false);
                    SYMLINK3res result = await V3Nfs.SymLinkAsync(nfs, readOnlyRoot, "nope", "t", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "SYMLINK on a read-only export");
                },
                cancellationToken);
        }

        private static Task MkNodBadTypeAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    ftype3[] types = new[] { ftype3.NF3REG, ftype3.NF3DIR, ftype3.NF3LNK };
                    foreach (ftype3 type in types)
                    {
                        MKNOD3res result = await V3Nfs.MkNodAsync(nfs, root, "node-" + type, type, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3ERR_BADTYPE, "MKNOD of " + type);
                        V3Expect.True(result.resfail?.dir_wcc is not null, "MKNOD failure carries dir_wcc.");
                    }
                },
                cancellationToken);
        }

        private static Task MkNodNotSuppAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    ftype3[] types = new[] { ftype3.NF3CHR, ftype3.NF3BLK, ftype3.NF3SOCK, ftype3.NF3FIFO };
                    foreach (ftype3 type in types)
                    {
                        MKNOD3res result = await V3Nfs.MkNodAsync(nfs, root, "node-" + type, type, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTSUPP, "MKNOD of " + type);
                    }
                },
                cancellationToken);
        }

        private static Task MkNodExistAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "present", ct).ConfigureAwait(false);
                    MKNOD3res result = await V3Nfs.MkNodAsync(nfs, root, "present", ftype3.NF3FIFO, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_EXIST, "MKNOD over an existing name");
                },
                cancellationToken);
        }

        private static Task MkNodReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await ReadOnlyRootAsync(server, ct).ConfigureAwait(false);
                    MKNOD3res result = await V3Nfs.MkNodAsync(nfs, readOnlyRoot, "nope", ftype3.NF3FIFO, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "MKNOD on a read-only export");
                },
                cancellationToken);
        }
    }
}
