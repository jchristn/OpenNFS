namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for LOOKUP, READLINK and READ (RFC 1813 3.3.3, 3.3.5 and 3.3.6).
    /// </summary>
    internal static class NfsV3ServerLookupReadCases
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
                ComplianceCases.Server(Protocol, "LookupReturnsHandleAndBothAttributes", "RFC 1813 3.3.3: LOOKUP returns the object handle, its attributes and the directory attributes; '.' and '..' of the root resolve", new[] { "LOOKUP" }, LookupAsync),
                ComplianceCases.Server(Protocol, "LookupMissingNameIsNoEnt", "RFC 1813 3.3.3: LOOKUP of a missing name is NFS3ERR_NOENT with dir_attributes", new[] { "LOOKUP" }, LookupNoEntAsync, new[] { "LOOKUP:NFS3ERR_NOENT" }),
                ComplianceCases.Server(Protocol, "LookupInFileIsNotDir", "RFC 1813 3.3.3: LOOKUP with a regular file as the directory is NFS3ERR_NOTDIR", new[] { "LOOKUP" }, LookupNotDirAsync, new[] { "LOOKUP:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "LookupLongNameIsNameTooLong", "RFC 1813 3.3.3: LOOKUP of a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "LOOKUP" }, LookupNameTooLongAsync, new[] { "LOOKUP:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "ReadLinkReturnsTarget", "RFC 1813 3.3.5: READLINK returns the link text and the link attributes", new[] { "READLINK", "SYMLINK" }, ReadLinkAsync),
                ComplianceCases.Server(Protocol, "ReadLinkOfFileIsInval", "RFC 1813 3.3.5: READLINK of an object that is not a symbolic link is NFS3ERR_INVAL", new[] { "READLINK" }, ReadLinkInvalAsync, new[] { "READLINK:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "ReadReturnsDataCountAndEof", "RFC 1813 3.3.6: READ returns count, data, eof and file attributes; a read at end of file is count 0 and eof", new[] { "READ" }, ReadAsync),
                ComplianceCases.Server(Protocol, "ReadOfDirectoryIsInvalOrIsDir", "RFC 1813 3.3.6: READ of a directory is refused (NFS3ERR_INVAL, or NFS3ERR_ISDIR as RFC 1813 2.6 allows)", new[] { "READ" }, ReadDirectoryAsync, new[] { "READ:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "ReadOfUnreadableFileIsAcces", "RFC 1813 3.3.6: READ of a file the server process cannot open is NFS3ERR_ACCES", new[] { "READ" }, ReadAccessDeniedAsync, new[] { "READ:NFS3ERR_ACCES" }, skipReason: V3Platform.PermissionSkipReason),
                ComplianceCases.Server(Protocol, "OwnerReadsAndWritesAfterChmodZero", "RFC 1813 4.4: the owner of a file keeps reading and writing it after its mode is changed to 0000 (owner override), and the mode stays 0000", new[] { "READ", "WRITE", "COMMIT" }, OwnerOverrideAsync, skipReason: V3Platform.PermissionSkipReason),
            };
        }

        private static Task LookupAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "l.txt", ct).ConfigureAwait(false);
                    LOOKUP3res result = await V3Nfs.LookupAsync(nfs, root, "l.txt", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "LOOKUP l.txt");
                    V3Expect.Handle(result.resok!.@object!.data!, "LOOKUP");
                    V3Expect.PostOp(result.resok.obj_attributes, ftype3.NF3REG, "LOOKUP obj_attributes");
                    V3Expect.PostOp(result.resok.dir_attributes, ftype3.NF3DIR, "LOOKUP dir_attributes");

                    GETATTR3res byLookup = await V3Nfs.GetAttrAsync(nfs, result.resok.@object.data!, ct).ConfigureAwait(false);
                    GETATTR3res byCreate = await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false);
                    V3Expect.True(byLookup.resok!.obj_attributes!.fileid!.Value!.Value == byCreate.resok!.obj_attributes!.fileid!.Value!.Value, "LOOKUP and CREATE handles must name the same object.");

                    LOOKUP3res dot = await V3Nfs.LookupAsync(nfs, root, ".", ct).ConfigureAwait(false);
                    V3Expect.Status(dot.status, nfsstat3.NFS3_OK, "LOOKUP .");
                    V3Expect.PostOp(dot.resok!.obj_attributes, ftype3.NF3DIR, "LOOKUP .");

                    byte[] child = await V3Nfs.MakeDirectoryAsync(nfs, root, "child", ct).ConfigureAwait(false);
                    LOOKUP3res dotDot = await V3Nfs.LookupAsync(nfs, child, "..", ct).ConfigureAwait(false);
                    V3Expect.Status(dotDot.status, nfsstat3.NFS3_OK, "LOOKUP .. of a subdirectory");
                    GETATTR3res rootAttributes = await V3Nfs.GetAttrAsync(nfs, root, ct).ConfigureAwait(false);
                    V3Expect.True(dotDot.resok!.obj_attributes!.attributes!.fileid!.Value!.Value == rootAttributes.resok!.obj_attributes!.fileid!.Value!.Value, "LOOKUP .. must return the parent directory.");
                },
                cancellationToken);
        }

        private static Task LookupNoEntAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    LOOKUP3res result = await V3Nfs.LookupAsync(nfs, root, "missing", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOENT, "LOOKUP of a missing name");
                    V3Expect.PostOp(result.resfail?.dir_attributes, ftype3.NF3DIR, "LOOKUP NFS3ERR_NOENT dir_attributes");
                },
                cancellationToken);
        }

        private static Task LookupNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "plain", ct).ConfigureAwait(false);
                    LOOKUP3res result = await V3Nfs.LookupAsync(nfs, file, "x", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "LOOKUP in a regular file");
                },
                cancellationToken);
        }

        private static Task LookupNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    PATHCONF3res pathConf = await V3Nfs.PathConfAsync(nfs, root, ct).ConfigureAwait(false);
                    string name = new string('n', (int)pathConf.resok!.name_max!.Value + 1);
                    LOOKUP3res result = await V3Nfs.LookupAsync(nfs, root, name, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "LOOKUP of a name one longer than name_max");
                },
                cancellationToken);
        }

        private static Task ReadLinkAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    SYMLINK3res link = await V3Nfs.SymLinkAsync(nfs, root, "link", "target/of/link", ct).ConfigureAwait(false);
                    V3Expect.Status(link.status, nfsstat3.NFS3_OK, "SYMLINK");
                    byte[] linkHandle = link.resok?.obj?.handle_follows == true ? link.resok.obj.handle!.data! : await V3Nfs.LookupHandleAsync(nfs, root, "link", ct).ConfigureAwait(false);
                    READLINK3res result = await V3Nfs.ReadLinkAsync(nfs, linkHandle, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "READLINK");
                    V3Expect.True(result.resok!.data!.Value == "target/of/link", "READLINK must return the link text unchanged, got '" + result.resok.data.Value + "'.");
                    V3Expect.PostOp(result.resok.symlink_attributes, ftype3.NF3LNK, "READLINK symlink_attributes");
                },
                cancellationToken);
        }

        private static Task ReadLinkInvalAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "notalink", ct).ConfigureAwait(false);
                    READLINK3res result = await V3Nfs.ReadLinkAsync(nfs, file, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_INVAL, "READLINK of a regular file");
                },
                cancellationToken);
        }

        private static Task ReadAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] content = Encoding.ASCII.GetBytes("0123456789");
                    File.WriteAllBytes(Path.Combine(server.ExportDirectory, "r.txt"), content);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, root, "r.txt", ct).ConfigureAwait(false);

                    READ3res middle = await V3Nfs.ReadAsync(nfs, file, 2, 4, ct).ConfigureAwait(false);
                    V3Expect.Status(middle.status, nfsstat3.NFS3_OK, "READ 2..6");
                    V3Expect.PostOp(middle.resok?.file_attributes, ftype3.NF3REG, "READ file_attributes");
                    V3Expect.True(middle.resok!.count!.Value!.Value == 4 && Encoding.ASCII.GetString(middle.resok.data!) == "2345", "READ must return the 4 requested bytes with count 4.");
                    V3Expect.True(!middle.resok.eof, "READ that ends before end of file must not set eof.");

                    READ3res tail = await V3Nfs.ReadAsync(nfs, file, 6, 100, ct).ConfigureAwait(false);
                    V3Expect.True(tail.resok!.count!.Value!.Value == 4 && tail.resok.data!.Length == 4 && tail.resok.eof, "READ through end of file returns the remaining 4 bytes and eof.");

                    READ3res past = await V3Nfs.ReadAsync(nfs, file, 50, 10, ct).ConfigureAwait(false);
                    V3Expect.Status(past.status, nfsstat3.NFS3_OK, "READ past end of file");
                    V3Expect.True(past.resok!.count!.Value!.Value == 0 && past.resok.data!.Length == 0 && past.resok.eof, "READ past end of file returns count 0 and eof (RFC 1813 3.3.6).");
                },
                cancellationToken);
        }

        private static Task ReadDirectoryAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    READ3res result = await V3Nfs.ReadAsync(nfs, root, 0, 10, ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_INVAL || result.status == nfsstat3.NFS3ERR_ISDIR, "READ of a directory must be NFS3ERR_INVAL or NFS3ERR_ISDIR, got " + result.status + ".");
                },
                cancellationToken);
        }

        private static Task ReadAccessDeniedAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    string path = Path.Combine(server.ExportDirectory, "secret.txt");
                    File.WriteAllText(path, "secret");
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, root, "secret.txt", ct).ConfigureAwait(false);
                    V3Platform.SetMode(path, UnixFileMode.None);
                    try
                    {
                        // An AUTH_NONE caller is not the owner, so the owner override of RFC 1813 4.4 does not apply.
                        nfs.AuthSys = false;
                        READ3res result = await V3Nfs.ReadAsync(nfs, file, 0, 6, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3ERR_ACCES, "READ of a mode 0000 file by a caller that is not its owner");
                    }
                    finally
                    {
                        V3Platform.SetMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                },
                cancellationToken);
        }

        private static Task OwnerOverrideAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    // The server reports uid 0 as every object's owner, so the AUTH_SYS uid 0 caller is the owner.
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "chmod0.bin", ct).ConfigureAwait(false);
                    string path = Path.Combine(server.ExportDirectory, "chmod0.bin");
                    V3Platform.SetMode(path, UnixFileMode.None);
                    try
                    {
                        WRITE3res write = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 7, 8, 9 }, stable_how.UNSTABLE, ct).ConfigureAwait(false);
                        V3Expect.Status(write.status, nfsstat3.NFS3_OK, "WRITE by the owner after chmod 0");
                        COMMIT3res commit = await V3Nfs.CommitAsync(nfs, file, 0, 0, ct).ConfigureAwait(false);
                        V3Expect.Status(commit.status, nfsstat3.NFS3_OK, "COMMIT by the owner after chmod 0");
                        READ3res read = await V3Nfs.ReadAsync(nfs, file, 0, 3, ct).ConfigureAwait(false);
                        V3Expect.Status(read.status, nfsstat3.NFS3_OK, "READ by the owner after chmod 0");
                        V3Expect.True(read.resok!.data!.Length == 3 && read.resok.data[0] == 7 && read.resok.data[2] == 9, "READ after chmod 0 must return the bytes written.");
                        if (!System.OperatingSystem.IsWindows())
                        {
                            V3Expect.True(File.GetUnixFileMode(path) == UnixFileMode.None, "Owner override must leave the file's mode at 0000, got " + File.GetUnixFileMode(path) + ".");
                        }

                        nfs.AuthSys = false;
                        WRITE3res other = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 1 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                        V3Expect.Status(other.status, nfsstat3.NFS3ERR_ACCES, "WRITE after chmod 0 by a caller that is not the owner");
                    }
                    finally
                    {
                        V3Platform.SetMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                },
                cancellationToken);
        }
    }
}
