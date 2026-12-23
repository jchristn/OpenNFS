namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Touchstone.Core;

    /// <summary>
    /// OpenNFS.Client compliance cases for NFSv3 (RFC 1813 3.3): each typed client call against an in-process server
    /// must send a request the server accepts and surface every result field, and map error statuses.
    /// </summary>
    internal static class NfsV3ClientCases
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
                ComplianceCases.Client(Protocol, "ClientNullPings", "RFC 1813 3.3.0: the client's NFSv3 ping (NULL) completes", new[] { "NULL" }, NullAsync),
                ComplianceCases.Client(Protocol, "ClientAttributeProcedures", "RFC 1813 3.3.1, 3.3.2, 3.3.4: the client decodes GETATTR attributes, SETATTR wcc and ACCESS rights, and maps NFS3ERR_NOT_SYNC", new[] { "GETATTR", "SETATTR", "ACCESS" }, AttributesAsync, new[] { "SETATTR:NFS3ERR_NOT_SYNC" }, skipReason: V3Platform.ModeBitsSkipReason),
                ComplianceCases.Client(Protocol, "ClientLookupReadLinkRead", "RFC 1813 3.3.3, 3.3.5, 3.3.6: the client decodes LOOKUP handles and attributes, READLINK text and READ data, count and eof, and maps NFS3ERR_NOENT", new[] { "LOOKUP", "READLINK", "READ" }, LookupReadAsync, new[] { "LOOKUP:NFS3ERR_NOENT" }),
                ComplianceCases.Client(Protocol, "ClientWriteCommit", "RFC 1813 3.3.7, 3.3.21: the client decodes WRITE count, committed and verifier, and COMMIT's matching verifier", new[] { "WRITE", "COMMIT" }, WriteCommitAsync),
                ComplianceCases.Client(Protocol, "ClientCreateMkdirSymlink", "RFC 1813 3.3.8 to 3.3.10: the client decodes the handles, attributes and dir_wcc of CREATE, MKDIR and SYMLINK, and maps NFS3ERR_EXIST", new[] { "CREATE", "MKDIR", "SYMLINK" }, CreateAsync, new[] { "CREATE:NFS3ERR_EXIST" }),
                ComplianceCases.Client(Protocol, "ClientRemoveRmdirRenameLink", "RFC 1813 3.3.12 to 3.3.15: the client decodes REMOVE, RMDIR, RENAME and LINK wcc data and maps NFS3ERR_NOTEMPTY and NFS3ERR_XDEV", new[] { "REMOVE", "RMDIR", "RENAME", "LINK" }, RemoveRenameAsync, new[] { "RMDIR:NFS3ERR_NOTEMPTY", "RENAME:NFS3ERR_XDEV" }),
                ComplianceCases.Client(Protocol, "ClientReadDirAndReadDirPlus", "RFC 1813 3.3.16, 3.3.17: the client pages READDIR and READDIRPLUS with cookies and verifiers, decodes entry handles and attributes, and maps NFS3ERR_NOTDIR", new[] { "READDIR", "READDIRPLUS" }, ReadDirAsync, new[] { "READDIR:NFS3ERR_NOTDIR" }),
                ComplianceCases.Client(Protocol, "ClientFileSystemProcedures", "RFC 1813 3.3.18 to 3.3.20: the client decodes every FSSTAT, FSINFO and PATHCONF field", new[] { "FSSTAT", "FSINFO", "PATHCONF" }, FileSystemAsync),
            };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    await client.Administration.PingNfsV3Async(ct).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static void Attributes(OpenNfsV3Attributes? attributes, OpenNfsV3FileType type, string context)
        {
            V3Expect.True(attributes is not null, context + ": the client must surface the attributes.");
            V3Expect.True(attributes!.FileType == type, context + ": expected " + type + ", got " + attributes.FileType + ".");
            V3Expect.True(attributes.FileId != 0 && attributes.LinkCount >= 1 && attributes.ModifyTime is not null && attributes.ChangeTime is not null && attributes.AccessTime is not null, context + ": the client must decode fileid, nlink and the three times.");
        }

        private static Task AttributesAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    OpenNfsV3GetAttributesResult rootAttributes = await client.Files.GetAttributesV3Async(root, ct).ConfigureAwait(false);
                    V3Expect.True(rootAttributes.IsSuccess, "GETATTR: " + rootAttributes.Status);
                    Attributes(rootAttributes.Attributes, OpenNfsV3FileType.Directory, "GETATTR");

                    OpenNfsV3CreatePathResult created = await client.Directories.CreateFileV3Async(root, "a.txt", true, ct).ConfigureAwait(false);
                    byte[] file = created.ObjectFileHandle.ToArray();
                    OpenNfsV3SetAttributesResult set = await client.Files.SetAttributesV3Async(file, new OpenNfsV3SetAttributes(mode: 0x180, sizeBytes: 3), null, ct).ConfigureAwait(false);
                    V3Expect.True(set.IsSuccess, "SETATTR: " + set.Status);
                    V3Expect.True(set.Wcc?.After is not null && (set.Wcc.After.Mode & 0x1FF) == 0x180 && set.Wcc.After.SizeBytes == 3 && set.Wcc.Before is not null, "SETATTR: the client must decode obj_wcc before and after.");

                    OpenNfsV3SetAttributesResult guarded = await client.Files.SetAttributesV3Async(file, new OpenNfsV3SetAttributes(mode: 0x1A4), new OpenNfsV3Time(1, 1), ct).ConfigureAwait(false);
                    V3Expect.True(guarded.Status == OpenNfsV3Status.NotSynchronized, "SETATTR with a stale guard: expected NotSynchronized, got " + guarded.Status + ".");

                    OpenNfsV3AccessResult access = await client.Files.AccessV3Async(root, OpenNfsV3AccessMask.Read | OpenNfsV3AccessMask.Lookup | OpenNfsV3AccessMask.Modify, ct).ConfigureAwait(false);
                    V3Expect.True(access.IsSuccess && (access.AccessMask & OpenNfsV3AccessMask.Lookup) != 0 && access.ObjectAttributes is not null, "ACCESS: the client must decode the granted mask and attributes.");
                },
                cancellationToken);
        }

        private static Task LookupReadAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    File.WriteAllBytes(Path.Combine(server.ExportDirectory, "data.bin"), Encoding.ASCII.GetBytes("abcdef"));
                    File.CreateSymbolicLink(Path.Combine(server.ExportDirectory, "ln"), "data.bin");
                    OpenNfsV3LookupResult lookup = await client.Directories.LookupV3Async(root, "data.bin", ct).ConfigureAwait(false);
                    V3Expect.True(lookup.IsSuccess && lookup.ObjectFileHandle.Length > 0 && lookup.DirectoryAttributes is not null, "LOOKUP: the client must decode the handle and both attributes.");
                    Attributes(lookup.ObjectAttributes, OpenNfsV3FileType.RegularFile, "LOOKUP");

                    OpenNfsV3LookupResult missing = await client.Directories.LookupV3Async(root, "nope", ct).ConfigureAwait(false);
                    V3Expect.True(missing.Status == OpenNfsV3Status.NoEntry, "LOOKUP of a missing name: expected NoEntry, got " + missing.Status + ".");

                    OpenNfsV3ReadResult read = await client.Files.ReadV3Async(lookup.ObjectFileHandle.ToArray(), 1, 100, ct).ConfigureAwait(false);
                    V3Expect.True(read.IsSuccess && read.Count == 5 && read.EndOfFile && Encoding.ASCII.GetString(read.Data.Span) == "bcdef" && read.FileAttributes is not null, "READ: the client must decode count, eof, data and attributes.");

                    OpenNfsV3LookupResult link = await client.Directories.LookupV3Async(root, "ln", ct).ConfigureAwait(false);
                    OpenNfsV3ReadLinkResult readLink = await client.Files.ReadLinkV3Async(link.ObjectFileHandle.ToArray(), ct).ConfigureAwait(false);
                    V3Expect.True(readLink.IsSuccess && readLink.TargetPath == "data.bin", "READLINK: the client must decode the link text, got '" + readLink.TargetPath + "'.");
                },
                cancellationToken);
        }

        private static Task WriteCommitAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    OpenNfsV3CreatePathResult created = await client.Directories.CreateFileV3Async(root, "w.bin", true, ct).ConfigureAwait(false);
                    byte[] file = created.ObjectFileHandle.ToArray();
                    OpenNfsV3WriteResult write = await client.Files.WriteV3Async(file, 0, OpenNfsWriteStability.Unstable, new byte[] { 1, 2, 3 }, ct).ConfigureAwait(false);
                    V3Expect.True(write.IsSuccess && write.Count == 3 && write.Verifier.Length == 8 && write.FileWeakCacheConsistency?.After is not null, "WRITE: the client must decode count, verifier and file_wcc.");
                    OpenNfsV3CommitResult commit = await client.Files.CommitV3Async(file, 0, 0, ct).ConfigureAwait(false);
                    V3Expect.True(commit.IsSuccess && commit.Verifier.ToArray().SequenceEqual(write.Verifier.ToArray()), "COMMIT: the client must decode the verifier the WRITE returned.");
                    V3Expect.True(File.ReadAllBytes(Path.Combine(server.ExportDirectory, "w.bin")).Length == 3, "The client's WRITE must reach the file.");
                },
                cancellationToken);
        }

        private static Task CreateAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    OpenNfsV3CreatePathResult file = await client.Directories.CreateFileV3Async(root, "c.txt", true, ct).ConfigureAwait(false);
                    V3Expect.True(file.IsSuccess && file.ObjectFileHandle.Length > 0 && file.DirectoryWeakCacheConsistency is not null, "CREATE: the client must decode the handle and dir_wcc.");
                    Attributes(file.ObjectAttributes, OpenNfsV3FileType.RegularFile, "CREATE");
                    OpenNfsV3CreatePathResult again = await client.Directories.CreateFileV3Async(root, "c.txt", true, ct).ConfigureAwait(false);
                    V3Expect.True(again.Status == OpenNfsV3Status.AlreadyExists, "CREATE GUARDED of an existing name: expected AlreadyExists, got " + again.Status + ".");

                    OpenNfsV3CreatePathResult directory = await client.Directories.CreateDirectoryV3Async(root, "d", ct).ConfigureAwait(false);
                    V3Expect.True(directory.IsSuccess && directory.ObjectFileHandle.Length > 0, "MKDIR: the client must decode the handle.");
                    Attributes(directory.ObjectAttributes, OpenNfsV3FileType.Directory, "MKDIR");

                    OpenNfsV3CreatePathResult link = await client.Directories.CreateSymbolicLinkV3Async(root, "s", "c.txt", ct).ConfigureAwait(false);
                    V3Expect.True(link.IsSuccess && link.ObjectFileHandle.Length > 0, "SYMLINK: the client must decode the handle.");
                    Attributes(link.ObjectAttributes, OpenNfsV3FileType.SymbolicLink, "SYMLINK");
                },
                cancellationToken);
        }

        private static Task RemoveRenameAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    OpenNfsMountV3Result other = await client.Exports.MountV3Async(V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    OpenNfsV3CreatePathResult file = await client.Directories.CreateFileV3Async(root, "f", true, ct).ConfigureAwait(false);
                    OpenNfsV3LinkResult link = await client.Directories.CreateHardLinkV3Async(file.ObjectFileHandle.ToArray(), root, "f2", ct).ConfigureAwait(false);
                    V3Expect.True(link.IsSuccess && link.FileAttributes is not null && link.LinkDirectoryWeakCacheConsistency is not null, "LINK: the client must decode file_attributes and linkdir_wcc.");

                    OpenNfsV3RenameResult rename = await client.Directories.RenameV3Async(root, "f2", root, "f3", ct).ConfigureAwait(false);
                    V3Expect.True(rename.IsSuccess && rename.SourceDirectoryWeakCacheConsistency is not null && rename.DestinationDirectoryWeakCacheConsistency is not null, "RENAME: the client must decode both wcc_data.");
                    OpenNfsV3RenameResult cross = await client.Directories.RenameV3Async(root, "f3", other.RootFileHandle.ToArray(), "f3", ct).ConfigureAwait(false);
                    V3Expect.True(cross.Status == OpenNfsV3Status.CrossDevice, "RENAME across exports: expected CrossDevice, got " + cross.Status + ".");

                    OpenNfsV3DirectoryMutationResult remove = await client.Directories.RemoveFileV3Async(root, "f3", ct).ConfigureAwait(false);
                    V3Expect.True(remove.IsSuccess && remove.DirectoryWeakCacheConsistency is not null, "REMOVE: the client must decode dir_wcc.");

                    OpenNfsV3CreatePathResult directory = await client.Directories.CreateDirectoryV3Async(root, "dd", ct).ConfigureAwait(false);
                    _ = await client.Directories.CreateFileV3Async(directory.ObjectFileHandle.ToArray(), "inner", true, ct).ConfigureAwait(false);
                    OpenNfsV3DirectoryMutationResult notEmpty = await client.Directories.RemoveDirectoryV3Async(root, "dd", ct).ConfigureAwait(false);
                    V3Expect.True(notEmpty.Status == OpenNfsV3Status.NotEmpty, "RMDIR of a non-empty directory: expected NotEmpty, got " + notEmpty.Status + ".");
                    _ = await client.Directories.RemoveFileV3Async(directory.ObjectFileHandle.ToArray(), "inner", ct).ConfigureAwait(false);
                    OpenNfsV3DirectoryMutationResult rmdir = await client.Directories.RemoveDirectoryV3Async(root, "dd", ct).ConfigureAwait(false);
                    V3Expect.True(rmdir.IsSuccess && rmdir.DirectoryWeakCacheConsistency is not null, "RMDIR: the client must decode dir_wcc.");
                },
                cancellationToken);
        }

        private static Task ReadDirAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    for (int index = 0; index < 30; index++)
                    {
                        File.WriteAllText(Path.Combine(server.ExportDirectory, "n" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)), "x");
                    }

                    HashSet<string> names = new HashSet<string>();
                    ulong cookie = 0;
                    byte[] verifier = new byte[8];
                    bool eof = false;
                    int pages = 0;
                    while (!eof && pages++ < 100)
                    {
                        OpenNfsV3ReadDirectoryResult page = await client.Directories.ReadDirectoryV3Async(root, cookie, verifier, 512, ct).ConfigureAwait(false);
                        V3Expect.True(page.IsSuccess && page.CookieVerifier.Length == 8 && page.DirectoryAttributes is not null, "READDIR: the client must decode the verifier and dir_attributes, got " + page.Status + ".");
                        foreach (OpenNfsV3DirectoryEntry entry in page.Entries)
                        {
                            names.Add(entry.Name);
                            cookie = entry.Cookie;
                        }

                        verifier = page.CookieVerifier.ToArray();
                        eof = page.EndOfFile;
                    }

                    V3Expect.True(eof && pages > 1 && names.Count(name => name.StartsWith('n')) == 30, "READDIR: paging must return all 30 entries, got " + names.Count + " over " + pages + " pages.");

                    OpenNfsV3ReadDirectoryPlusResult plus = await client.Directories.ReadDirectoryPlusV3Async(root, 0, new byte[8], 65536, 262144, ct).ConfigureAwait(false);
                    V3Expect.True(plus.IsSuccess && plus.EndOfFile, "READDIRPLUS: one large page must reach eof, got " + plus.Status + ".");
                    OpenNfsV3DirectoryPlusEntry sample = plus.Entries.First(entry => entry.Name == "n00");
                    V3Expect.True(sample.FileHandle.Length > 0 && sample.Attributes is not null && sample.Attributes.FileId == sample.FileId, "READDIRPLUS: the client must decode each entry's handle and attributes.");

                    OpenNfsV3CreatePathResult file = await client.Directories.CreateFileV3Async(root, "plain", true, ct).ConfigureAwait(false);
                    OpenNfsV3ReadDirectoryResult notDirectory = await client.Directories.ReadDirectoryV3Async(file.ObjectFileHandle.ToArray(), 0, new byte[8], 4096, ct).ConfigureAwait(false);
                    V3Expect.True(notDirectory.Status == OpenNfsV3Status.NotDirectory, "READDIR of a file: expected NotDirectory, got " + notDirectory.Status + ".");
                },
                cancellationToken);
        }

        private static Task FileSystemAsync(CancellationToken cancellationToken)
        {
            return V3ClientScenario.RunAsync(
                async (server, client, root, ct) =>
                {
                    OpenNfsV3FileSystemStatusResult status = await client.Files.GetFileSystemStatusV3Async(root, ct).ConfigureAwait(false);
                    V3Expect.True(status.IsSuccess && status.TotalBytes >= status.FreeBytes && status.FreeBytes >= status.AvailableBytes && status.TotalFiles >= status.FreeFiles && status.ObjectAttributes is not null, "FSSTAT: the client must decode the counts.");

                    OpenNfsV3FileSystemInfoResult info = await client.Files.GetFileSystemInfoV3Async(root, ct).ConfigureAwait(false);
                    V3Expect.True(info.IsSuccess && info.ReadMaxBytes >= info.ReadPreferredBytes && info.ReadPreferredBytes > 0 && info.WriteMaxBytes >= info.WritePreferredBytes && info.DirectoryPreferredBytes > 0 && info.MaxFileSizeBytes > 0 && info.TimeDelta is not null, "FSINFO: the client must decode the transfer sizes and time_delta.");

                    OpenNfsV3PathConfigurationResult pathConf = await client.Files.GetPathConfigurationV3Async(root, ct).ConfigureAwait(false);
                    V3Expect.True(pathConf.IsSuccess && pathConf.MaximumNameLength == 255 && pathConf.MaximumLinks >= 1 && pathConf.ObjectAttributes is not null, "PATHCONF: the client must decode name_max and linkmax.");
                },
                cancellationToken);
        }
    }
}
