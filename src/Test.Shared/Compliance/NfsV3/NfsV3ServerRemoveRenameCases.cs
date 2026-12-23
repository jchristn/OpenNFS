namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for REMOVE, RMDIR, RENAME and LINK (RFC 1813 3.3.12 to 3.3.15).
    /// </summary>
    internal static class NfsV3ServerRemoveRenameCases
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
                ComplianceCases.Server(Protocol, "RemoveDeletesFileAndReturnsDirWcc", "RFC 1813 3.3.12: REMOVE deletes the entry and returns dir_wcc", new[] { "REMOVE" }, RemoveAsync),
                ComplianceCases.Server(Protocol, "RemoveMissingIsNoEnt", "RFC 1813 3.3.12: REMOVE of a missing name is NFS3ERR_NOENT", new[] { "REMOVE" }, RemoveNoEntAsync, new[] { "REMOVE:NFS3ERR_NOENT" }),
                ComplianceCases.Server(Protocol, "RemoveInFileIsNotDir", "RFC 1813 3.3.12: REMOVE with a regular file as the directory is NFS3ERR_NOTDIR", new[] { "REMOVE" }, RemoveNotDirAsync, new[] { "REMOVE:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "RemoveLongNameIsNameTooLong", "RFC 1813 3.3.12: REMOVE of a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "REMOVE" }, RemoveNameTooLongAsync, new[] { "REMOVE:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "RemoveOnReadOnlyExportIsRofs", "RFC 1813 3.3.12: REMOVE on a read-only export is NFS3ERR_ROFS", new[] { "REMOVE" }, RemoveReadOnlyAsync, new[] { "REMOVE:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "RmDirDeletesEmptyDirectory", "RFC 1813 3.3.13: RMDIR deletes an empty directory and returns dir_wcc", new[] { "RMDIR" }, RmDirAsync),
                ComplianceCases.Server(Protocol, "RmDirNonEmptyIsNotEmpty", "RFC 1813 3.3.13: RMDIR of a non-empty directory is NFS3ERR_NOTEMPTY", new[] { "RMDIR" }, RmDirNotEmptyAsync, new[] { "RMDIR:NFS3ERR_NOTEMPTY" }),
                ComplianceCases.Server(Protocol, "RmDirMissingIsNoEnt", "RFC 1813 3.3.13: RMDIR of a missing name is NFS3ERR_NOENT", new[] { "RMDIR" }, RmDirNoEntAsync, new[] { "RMDIR:NFS3ERR_NOENT" }),
                ComplianceCases.Server(Protocol, "RmDirOfFileIsNotDir", "RFC 1813 3.3.13: RMDIR of a regular file is NFS3ERR_NOTDIR", new[] { "RMDIR" }, RmDirNotDirAsync, new[] { "RMDIR:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "RmDirDotIsInvalAndDotDotIsExist", "RFC 1813 3.3.13: RMDIR of '.' is NFS3ERR_INVAL and of '..' is NFS3ERR_EXIST", new[] { "RMDIR" }, RmDirDotAsync, new[] { "RMDIR:NFS3ERR_INVAL", "RMDIR:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "RmDirOnReadOnlyExportIsRofs", "RFC 1813 3.3.13: RMDIR on a read-only export is NFS3ERR_ROFS", new[] { "RMDIR" }, RmDirReadOnlyAsync, new[] { "RMDIR:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "RenameMovesEntryWithBothWcc", "RFC 1813 3.3.14: RENAME moves the object, keeps its fileid, replaces a compatible target and returns fromdir_wcc and todir_wcc", new[] { "RENAME" }, RenameAsync),
                ComplianceCases.Server(Protocol, "RenameKeepsFileId", "RFC 1813 2.5 and 3.3.14: fileid identifies the file, so RENAME keeps it", new[] { "RENAME" }, RenameKeepsFileIdAsync),
                ComplianceCases.Server(Protocol, "RenameAcrossDirectoriesKeepsFileId", "RFC 1813 2.5, 3.3.14 and 3.3.17: a file and a directory moved to another directory keep their fileids in GETATTR, LOOKUP and READDIRPLUS", new[] { "RENAME" }, RenameAcrossDirectoriesKeepsFileIdAsync),
                ComplianceCases.Server(Protocol, "RenameMissingSourceIsNoEnt", "RFC 1813 3.3.14: RENAME of a missing source is NFS3ERR_NOENT", new[] { "RENAME" }, RenameNoEntAsync, new[] { "RENAME:NFS3ERR_NOENT" }),
                ComplianceCases.Server(Protocol, "RenameAcrossExportsIsXdev", "RFC 1813 3.3.14: RENAME between two exported file systems is NFS3ERR_XDEV", new[] { "RENAME" }, RenameXdevAsync, new[] { "RENAME:NFS3ERR_XDEV" }),
                ComplianceCases.Server(Protocol, "RenameIntoOwnSubdirectoryIsInval", "RFC 1813 3.3.14: RENAME of a directory into its own subtree is NFS3ERR_INVAL", new[] { "RENAME" }, RenameIntoSelfAsync, new[] { "RENAME:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "RenameOverNonEmptyDirectoryIsNotEmpty", "RFC 1813 3.3.14: RENAME of a directory onto a non-empty directory is NFS3ERR_NOTEMPTY (or NFS3ERR_EXIST)", new[] { "RENAME" }, RenameNotEmptyAsync, new[] { "RENAME:NFS3ERR_NOTEMPTY", "RENAME:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "RenameFileOntoDirectoryIsIsDir", "RFC 1813 3.3.14: RENAME of a file onto a directory is NFS3ERR_ISDIR (or NFS3ERR_EXIST)", new[] { "RENAME" }, RenameFileOntoDirectoryAsync, new[] { "RENAME:NFS3ERR_ISDIR", "RENAME:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "RenameDirectoryOntoFileIsNotDir", "RFC 1813 3.3.14: RENAME of a directory onto a file is NFS3ERR_NOTDIR (or NFS3ERR_EXIST)", new[] { "RENAME" }, RenameDirectoryOntoFileAsync, new[] { "RENAME:NFS3ERR_NOTDIR", "RENAME:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "RenameLongNameIsNameTooLong", "RFC 1813 3.3.14: RENAME to a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "RENAME" }, RenameNameTooLongAsync, new[] { "RENAME:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "RenameOnReadOnlyExportIsRofs", "RFC 1813 3.3.14: RENAME on a read-only export is NFS3ERR_ROFS", new[] { "RENAME" }, RenameReadOnlyAsync, new[] { "RENAME:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "LinkCreatesHardLinkWithAttributesAndWcc", "RFC 1813 3.3.15: LINK creates a second name for the file and returns file_attributes and linkdir_wcc", new[] { "LINK" }, LinkAsync),
                ComplianceCases.Server(Protocol, "LinkRaisesLinkCount", "RFC 1813 2.5 and 3.3.15: after LINK, file_attributes and GETATTR show nlink 2 and both names report one fileid", new[] { "LINK" }, LinkRaisesLinkCountAsync),
                ComplianceCases.Server(Protocol, "LinkExistingNameIsExist", "RFC 1813 3.3.15: LINK to an existing name is NFS3ERR_EXIST", new[] { "LINK" }, LinkExistAsync, new[] { "LINK:NFS3ERR_EXIST" }),
                ComplianceCases.Server(Protocol, "LinkAcrossExportsIsXdev", "RFC 1813 3.3.15: LINK across exported file systems is NFS3ERR_XDEV", new[] { "LINK" }, LinkXdevAsync, new[] { "LINK:NFS3ERR_XDEV" }),
                ComplianceCases.Server(Protocol, "LinkIntoFileIsNotDir", "RFC 1813 3.3.15: LINK with a regular file as link.dir is NFS3ERR_NOTDIR", new[] { "LINK" }, LinkNotDirAsync, new[] { "LINK:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "LinkLongNameIsNameTooLong", "RFC 1813 3.3.15: LINK to a name longer than name_max is NFS3ERR_NAMETOOLONG", new[] { "LINK" }, LinkNameTooLongAsync, new[] { "LINK:NFS3ERR_NAMETOOLONG" }),
                ComplianceCases.Server(Protocol, "LinkOnReadOnlyExportIsRofs", "RFC 1813 3.3.15: LINK on a read-only export is NFS3ERR_ROFS", new[] { "LINK" }, LinkReadOnlyAsync, new[] { "LINK:NFS3ERR_ROFS" }),
            };
        }

        private static string LongName()
        {
            return new string('y', 256);
        }

        private static Task RemoveAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "gone", ct).ConfigureAwait(false);
                    REMOVE3res result = await V3Nfs.RemoveAsync(nfs, root, "gone", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "REMOVE");
                    V3Expect.Wcc(result.resok?.dir_wcc, ftype3.NF3DIR, "REMOVE dir_wcc");
                    V3Expect.True(!File.Exists(Path.Combine(server.ExportDirectory, "gone")), "REMOVE must delete the file.");
                    LOOKUP3res lookup = await V3Nfs.LookupAsync(nfs, root, "gone", ct).ConfigureAwait(false);
                    V3Expect.Status(lookup.status, nfsstat3.NFS3ERR_NOENT, "LOOKUP after REMOVE");
                },
                cancellationToken);
        }

        private static Task RemoveNoEntAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    REMOVE3res result = await V3Nfs.RemoveAsync(nfs, root, "never", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOENT, "REMOVE of a missing name");
                    V3Expect.True(result.resfail?.dir_wcc is not null, "REMOVE failure carries dir_wcc.");
                },
                cancellationToken);
        }

        private static Task RemoveNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    REMOVE3res result = await V3Nfs.RemoveAsync(nfs, file, "x", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "REMOVE in a regular file");
                },
                cancellationToken);
        }

        private static Task RemoveNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    REMOVE3res result = await V3Nfs.RemoveAsync(nfs, root, LongName(), ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "REMOVE of a 256-byte name");
                },
                cancellationToken);
        }

        private static Task RemoveReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    REMOVE3res result = await V3Nfs.RemoveAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "REMOVE on a read-only export");
                    V3Expect.True(File.Exists(Path.Combine(server.ReadOnlyDirectory, "ro.txt")), "A refused REMOVE must keep the file.");
                },
                cancellationToken);
        }

        private static Task RmDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.MakeDirectoryAsync(nfs, root, "empty", ct).ConfigureAwait(false);
                    RMDIR3res result = await V3Nfs.RmDirAsync(nfs, root, "empty", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "RMDIR");
                    V3Expect.Wcc(result.resok?.dir_wcc, ftype3.NF3DIR, "RMDIR dir_wcc");
                    V3Expect.True(!Directory.Exists(Path.Combine(server.ExportDirectory, "empty")), "RMDIR must delete the directory.");
                },
                cancellationToken);
        }

        private static Task RmDirNotEmptyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] full = await V3Nfs.MakeDirectoryAsync(nfs, root, "full", ct).ConfigureAwait(false);
                    _ = await V3Nfs.CreateFileAsync(nfs, full, "inside", ct).ConfigureAwait(false);
                    RMDIR3res result = await V3Nfs.RmDirAsync(nfs, root, "full", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTEMPTY, "RMDIR of a non-empty directory");
                    V3Expect.True(Directory.Exists(Path.Combine(server.ExportDirectory, "full")), "A refused RMDIR must keep the directory.");
                },
                cancellationToken);
        }

        private static Task RmDirNoEntAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    RMDIR3res result = await V3Nfs.RmDirAsync(nfs, root, "nothere", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOENT, "RMDIR of a missing name");
                },
                cancellationToken);
        }

        private static Task RmDirNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "file", ct).ConfigureAwait(false);
                    RMDIR3res result = await V3Nfs.RmDirAsync(nfs, root, "file", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "RMDIR of a regular file");
                    V3Expect.True(File.Exists(Path.Combine(server.ExportDirectory, "file")), "A refused RMDIR must keep the file.");
                },
                cancellationToken);
        }

        private static Task RmDirDotAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] child = await V3Nfs.MakeDirectoryAsync(nfs, root, "c", ct).ConfigureAwait(false);
                    RMDIR3res dot = await V3Nfs.RmDirAsync(nfs, child, ".", ct).ConfigureAwait(false);
                    V3Expect.Status(dot.status, nfsstat3.NFS3ERR_INVAL, "RMDIR of '.'");
                    RMDIR3res dotDot = await V3Nfs.RmDirAsync(nfs, child, "..", ct).ConfigureAwait(false);
                    V3Expect.Status(dotDot.status, nfsstat3.NFS3ERR_EXIST, "RMDIR of '..'");
                    V3Expect.True(Directory.Exists(Path.Combine(server.ExportDirectory, "c")), "RMDIR of '.' or '..' must not remove anything.");
                },
                cancellationToken);
        }

        private static Task RmDirReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Directory.CreateDirectory(Path.Combine(server.ReadOnlyDirectory, "sub"));
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    RMDIR3res result = await V3Nfs.RmDirAsync(nfs, readOnlyRoot, "sub", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "RMDIR on a read-only export");
                },
                cancellationToken);
        }

        private static Task RenameAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] source = await V3Nfs.CreateFileAsync(nfs, root, "from", ct).ConfigureAwait(false);
                    GETATTR3res before = await V3Nfs.GetAttrAsync(nfs, source, ct).ConfigureAwait(false);
                    byte[] target = await V3Nfs.MakeDirectoryAsync(nfs, root, "dest", ct).ConfigureAwait(false);
                    _ = await V3Nfs.CreateFileAsync(nfs, target, "to", ct).ConfigureAwait(false);

                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "from", target, "to", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "RENAME over an existing file");
                    V3Expect.Wcc(result.resok?.fromdir_wcc, ftype3.NF3DIR, "RENAME fromdir_wcc");
                    V3Expect.Wcc(result.resok!.todir_wcc, ftype3.NF3DIR, "RENAME todir_wcc");
                    byte[] moved = await V3Nfs.LookupHandleAsync(nfs, target, "to", ct).ConfigureAwait(false);
                    V3Expect.True(File.Exists(Path.Combine(server.ExportDirectory, "dest", "to")) && !File.Exists(Path.Combine(server.ExportDirectory, "from")), "RENAME must move the file.");
                    V3Expect.True(moved.Length > 0 && before.status == nfsstat3.NFS3_OK, "RENAME target resolves.");
                    LOOKUP3res old = await V3Nfs.LookupAsync(nfs, root, "from", ct).ConfigureAwait(false);
                    V3Expect.Status(old.status, nfsstat3.NFS3ERR_NOENT, "LOOKUP of the old name after RENAME");

                    RENAME3res same = await V3Nfs.RenameAsync(nfs, target, "to", target, "to", ct).ConfigureAwait(false);
                    V3Expect.Status(same.status, nfsstat3.NFS3_OK, "RENAME of a name onto itself");
                },
                cancellationToken);
        }

        private static Task RenameKeepsFileIdAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] source = await V3Nfs.CreateFileAsync(nfs, root, "keep", ct).ConfigureAwait(false);
                    GETATTR3res before = await V3Nfs.GetAttrAsync(nfs, source, ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "keep", root, "kept", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "RENAME");
                    LOOKUP3res moved = await V3Nfs.LookupAsync(nfs, root, "kept", ct).ConfigureAwait(false);
                    V3Expect.True(moved.resok!.obj_attributes!.attributes!.fileid!.Value!.Value == before.resok!.obj_attributes!.fileid!.Value!.Value, "RENAME must keep the fileid.");
                },
                cancellationToken);
        }

        private static Task RenameAcrossDirectoriesKeepsFileIdAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] source = await V3Nfs.MakeDirectoryAsync(nfs, root, "src", ct).ConfigureAwait(false);
                    byte[] destination = await V3Nfs.MakeDirectoryAsync(nfs, root, "dst", ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, source, "file", ct).ConfigureAwait(false);
                    byte[] directory = await V3Nfs.MakeDirectoryAsync(nfs, source, "dir", ct).ConfigureAwait(false);
                    ulong fileId = (await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false)).resok!.obj_attributes!.fileid!.Value!.Value;
                    ulong directoryId = (await V3Nfs.GetAttrAsync(nfs, directory, ct).ConfigureAwait(false)).resok!.obj_attributes!.fileid!.Value!.Value;
                    V3Expect.True(fileId != directoryId, "Two objects must not share a fileid.");

                    RENAME3res moveFile = await V3Nfs.RenameAsync(nfs, source, "file", destination, "moved-file", ct).ConfigureAwait(false);
                    V3Expect.Status(moveFile.status, nfsstat3.NFS3_OK, "RENAME of a file to another directory");
                    RENAME3res moveDirectory = await V3Nfs.RenameAsync(nfs, source, "dir", destination, "moved-dir", ct).ConfigureAwait(false);
                    V3Expect.Status(moveDirectory.status, nfsstat3.NFS3_OK, "RENAME of a directory to another directory");

                    foreach ((string name, ulong expected) in new[] { ("moved-file", fileId), ("moved-dir", directoryId) })
                    {
                        LOOKUP3res lookup = await V3Nfs.LookupAsync(nfs, destination, name, ct).ConfigureAwait(false);
                        V3Expect.Status(lookup.status, nfsstat3.NFS3_OK, "LOOKUP of " + name);
                        ulong looked = lookup.resok!.obj_attributes!.attributes!.fileid!.Value!.Value;
                        V3Expect.True(looked == expected, "LOOKUP of " + name + " after RENAME must report the original fileid " + expected + ", got " + looked + ".");
                        GETATTR3res byHandle = await V3Nfs.GetAttrAsync(nfs, lookup.resok.@object!.data!, ct).ConfigureAwait(false);
                        V3Expect.True(byHandle.resok!.obj_attributes!.fileid!.Value!.Value == expected, "GETATTR of " + name + " after RENAME must report the original fileid.");
                    }

                    READDIRPLUS3res listing = await V3Nfs.ReadDirPlusAsync(nfs, destination, 0, new byte[8], 4096, 32768, ct).ConfigureAwait(false);
                    V3Expect.Status(listing.status, nfsstat3.NFS3_OK, "READDIRPLUS of the destination directory");
                    int seen = 0;
                    for (entryplus3list? list = listing.resok!.reply!.entries; list?.Value is not null; list = list.Value.nextentry)
                    {
                        entryplus3 entry = list.Value;
                        string name = entry.name!.Value!;
                        ulong expected = name == "moved-file" ? fileId : name == "moved-dir" ? directoryId : 0UL;
                        if (expected == 0UL)
                        {
                            continue;
                        }

                        seen++;
                        V3Expect.True(entry.fileid!.Value!.Value == expected, "READDIRPLUS entry " + name + " must carry the original fileid.");
                        V3Expect.True(entry.name_attributes?.attributes is null || entry.name_attributes.attributes.fileid!.Value!.Value == expected, "READDIRPLUS name_attributes of " + name + " must carry the original fileid.");
                    }

                    V3Expect.True(seen == 2, "READDIRPLUS of the destination must list both moved entries, saw " + seen + ".");
                },
                cancellationToken);
        }

        private static Task LinkRaisesLinkCountAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "counted", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, root, "counted2", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "LINK");
                    V3Expect.True(result.resok!.file_attributes!.attributes!.nlink!.Value == 2, "LINK: file_attributes must show nlink 2, got " + result.resok.file_attributes.attributes.nlink.Value + ".");
                    GETATTR3res after = await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false);
                    V3Expect.True(after.resok!.obj_attributes!.nlink!.Value == 2, "GETATTR after LINK must show nlink 2.");
                    LOOKUP3res alias = await V3Nfs.LookupAsync(nfs, root, "counted2", ct).ConfigureAwait(false);
                    V3Expect.True(alias.resok!.obj_attributes!.attributes!.fileid!.Value!.Value == after.resok.obj_attributes.fileid!.Value!.Value, "Both names of a hard link must report one fileid.");
                },
                cancellationToken);
        }

        private static Task RenameNoEntAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "absent", root, "x", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOENT, "RENAME of a missing source");
                    V3Expect.True(result.resfail?.fromdir_wcc is not null && result.resfail.todir_wcc is not null, "RENAME failure carries both wcc_data.");
                },
                cancellationToken);
        }

        private static Task RenameXdevAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] otherRoot = await server.MountAsync(V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "cross", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "cross", otherRoot, "cross", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_XDEV, "RENAME across exports");
                },
                cancellationToken);
        }

        private static Task RenameIntoSelfAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] parent = await V3Nfs.MakeDirectoryAsync(nfs, root, "p", ct).ConfigureAwait(false);
                    byte[] child = await V3Nfs.MakeDirectoryAsync(nfs, parent, "c", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "p", child, "p", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_INVAL, "RENAME of a directory into its own subdirectory");
                },
                cancellationToken);
        }

        private static Task RenameNotEmptyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.MakeDirectoryAsync(nfs, root, "a", ct).ConfigureAwait(false);
                    byte[] b = await V3Nfs.MakeDirectoryAsync(nfs, root, "b", ct).ConfigureAwait(false);
                    _ = await V3Nfs.CreateFileAsync(nfs, b, "keep", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "a", root, "b", ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_NOTEMPTY || result.status == nfsstat3.NFS3ERR_EXIST, "RENAME onto a non-empty directory must be NFS3ERR_NOTEMPTY or NFS3ERR_EXIST, got " + result.status + ".");
                    V3Expect.True(File.Exists(Path.Combine(server.ExportDirectory, "b", "keep")), "A refused RENAME must keep the target's contents.");
                },
                cancellationToken);
        }

        private static Task RenameFileOntoDirectoryAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "file", ct).ConfigureAwait(false);
                    _ = await V3Nfs.MakeDirectoryAsync(nfs, root, "dir", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "file", root, "dir", ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_ISDIR || result.status == nfsstat3.NFS3ERR_EXIST, "RENAME of a file onto a directory must be NFS3ERR_ISDIR or NFS3ERR_EXIST, got " + result.status + ".");
                },
                cancellationToken);
        }

        private static Task RenameDirectoryOntoFileAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "file", ct).ConfigureAwait(false);
                    _ = await V3Nfs.MakeDirectoryAsync(nfs, root, "dir", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "dir", root, "file", ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_NOTDIR || result.status == nfsstat3.NFS3ERR_EXIST, "RENAME of a directory onto a file must be NFS3ERR_NOTDIR or NFS3ERR_EXIST, got " + result.status + ".");
                },
                cancellationToken);
        }

        private static Task RenameNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "short", ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, root, "short", root, LongName(), ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "RENAME to a 256-byte name");
                },
                cancellationToken);
        }

        private static Task RenameReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    RENAME3res result = await V3Nfs.RenameAsync(nfs, readOnlyRoot, "ro.txt", readOnlyRoot, "moved.txt", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "RENAME on a read-only export");
                    V3Expect.True(File.Exists(Path.Combine(server.ReadOnlyDirectory, "ro.txt")), "A refused RENAME must keep the file.");
                },
                cancellationToken);
        }

        private static Task LinkAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "orig", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, root, "alias", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "LINK");
                    V3Expect.PostOp(result.resok?.file_attributes, ftype3.NF3REG, "LINK file_attributes");
                    V3Expect.Wcc(result.resok!.linkdir_wcc, ftype3.NF3DIR, "LINK linkdir_wcc");
                    V3Expect.True(File.Exists(Path.Combine(server.ExportDirectory, "alias")), "LINK must create the second name.");
                },
                cancellationToken);
        }

        private static Task LinkExistAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "one", ct).ConfigureAwait(false);
                    _ = await V3Nfs.CreateFileAsync(nfs, root, "two", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, root, "two", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_EXIST, "LINK to an existing name");
                },
                cancellationToken);
        }

        private static Task LinkXdevAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] otherRoot = await server.MountAsync(V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "here", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, otherRoot, "there", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_XDEV, "LINK across exports");
                },
                cancellationToken);
        }

        private static Task LinkNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "src", ct).ConfigureAwait(false);
                    byte[] notDirectory = await V3Nfs.CreateFileAsync(nfs, root, "plain", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, notDirectory, "l", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "LINK into a regular file");
                },
                cancellationToken);
        }

        private static Task LinkNameTooLongAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "src", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, root, LongName(), ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NAMETOOLONG, "LINK to a 256-byte name");
                },
                cancellationToken);
        }

        private static Task LinkReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    LINK3res result = await V3Nfs.LinkAsync(nfs, file, readOnlyRoot, "ro2.txt", ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "LINK on a read-only export");
                },
                cancellationToken);
        }
    }
}
