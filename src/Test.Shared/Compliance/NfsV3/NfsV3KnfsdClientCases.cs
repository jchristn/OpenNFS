namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// OpenNFS.Client NFSv3 compliance against the Linux kernel server (knfsd) in Docker: every typed NFSv3 client call
    /// must interoperate with a reference implementation, not only with OpenNFS.Server.
    /// </summary>
    internal static class NfsV3KnfsdClientCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV3;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            string[] names = new[]
            {
                "NULL", "GETATTR", "SETATTR", "LOOKUP", "ACCESS", "READLINK", "READ", "WRITE", "CREATE", "MKDIR", "SYMLINK",
                "REMOVE", "RMDIR", "RENAME", "LINK", "READDIR", "READDIRPLUS", "FSSTAT", "FSINFO", "PATHCONF", "COMMIT",
            };
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(Protocol, "ClientAgainstLinuxKnfsd", "RFC 1813 3.3: every typed NFSv3 client call interoperates with the Linux kernel NFS server", names, KnfsdAsync, new[] { "LOOKUP:NFS3ERR_NOENT", "CREATE:NFS3ERR_EXIST" }, TestCategories.Interop, V3KnfsdContainer.SkipReason),
            };
        }

        private static async Task KnfsdAsync(CancellationToken cancellationToken)
        {
            await using V3KnfsdContainer container = await V3KnfsdContainer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = V3KnfsdContainer.CreateClient();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingNfsV3Async(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async(V3KnfsdContainer.ExportPath, cancellationToken).ConfigureAwait(false);
            V3Expect.True(mount.IsSuccess, "knfsd MNT: " + mount.Status);
            byte[] root = mount.RootFileHandle.ToArray();
            CancellationToken ct = cancellationToken;

            OpenNfsV3GetAttributesResult rootAttributes = await client.Files.GetAttributesV3Async(root, ct).ConfigureAwait(false);
            V3Expect.True(rootAttributes.IsSuccess && rootAttributes.Attributes?.FileType == OpenNfsV3FileType.Directory, "knfsd GETATTR of the root: " + rootAttributes.Status);
            OpenNfsV3FileSystemStatusResult fsStat = await client.Files.GetFileSystemStatusV3Async(root, ct).ConfigureAwait(false);
            V3Expect.True(fsStat.IsSuccess && fsStat.TotalBytes >= fsStat.FreeBytes, "knfsd FSSTAT: " + fsStat.Status);
            OpenNfsV3FileSystemInfoResult fsInfo = await client.Files.GetFileSystemInfoV3Async(root, ct).ConfigureAwait(false);
            V3Expect.True(fsInfo.IsSuccess && fsInfo.ReadMaxBytes >= fsInfo.ReadPreferredBytes && fsInfo.ReadPreferredBytes > 0, "knfsd FSINFO: " + fsInfo.Status);
            OpenNfsV3PathConfigurationResult pathConf = await client.Files.GetPathConfigurationV3Async(root, ct).ConfigureAwait(false);
            V3Expect.True(pathConf.IsSuccess && pathConf.MaximumNameLength >= 255, "knfsd PATHCONF: " + pathConf.Status);

            OpenNfsV3LookupResult seeded = await client.Directories.LookupV3Async(root, "h.txt", ct).ConfigureAwait(false);
            V3Expect.True(seeded.IsSuccess && seeded.ObjectAttributes?.SizeBytes == 16, "knfsd LOOKUP h.txt: " + seeded.Status);
            OpenNfsV3ReadResult read = await client.Files.ReadV3Async(seeded.ObjectFileHandle.ToArray(), 0, 64, ct).ConfigureAwait(false);
            V3Expect.True(read.IsSuccess && read.EndOfFile && Encoding.ASCII.GetString(read.Data.Span) == "0123456789ABCDEF", "knfsd READ h.txt: " + read.Status);
            OpenNfsV3AccessResult access = await client.Files.AccessV3Async(seeded.ObjectFileHandle.ToArray(), OpenNfsV3AccessMask.Read | OpenNfsV3AccessMask.Modify, ct).ConfigureAwait(false);
            V3Expect.True(access.IsSuccess && (access.AccessMask & OpenNfsV3AccessMask.Read) != 0, "knfsd ACCESS: " + access.Status);
            OpenNfsV3LookupResult missing = await client.Directories.LookupV3Async(root, "missing", ct).ConfigureAwait(false);
            V3Expect.True(missing.Status == OpenNfsV3Status.NoEntry, "knfsd LOOKUP of a missing name: " + missing.Status);

            string fileName = "c-" + Guid.NewGuid().ToString("N");
            OpenNfsV3CreatePathResult created = await client.Directories.CreateFileV3Async(root, fileName, true, ct).ConfigureAwait(false);
            V3Expect.True(created.IsSuccess && created.ObjectFileHandle.Length > 0, "knfsd CREATE: " + created.Status);
            OpenNfsV3CreatePathResult again = await client.Directories.CreateFileV3Async(root, fileName, true, ct).ConfigureAwait(false);
            V3Expect.True(again.Status == OpenNfsV3Status.AlreadyExists, "knfsd CREATE GUARDED of an existing name: " + again.Status);
            byte[] file = created.ObjectFileHandle.ToArray();
            OpenNfsV3WriteResult write = await client.Files.WriteV3Async(file, 0, OpenNfsWriteStability.Unstable, new byte[] { 1, 2, 3, 4 }, ct).ConfigureAwait(false);
            V3Expect.True(write.IsSuccess && write.Count == 4 && write.Verifier.Length == 8, "knfsd WRITE: " + write.Status);
            OpenNfsV3CommitResult commit = await client.Files.CommitV3Async(file, 0, 0, ct).ConfigureAwait(false);
            V3Expect.True(commit.IsSuccess && commit.Verifier.ToArray().SequenceEqual(write.Verifier.ToArray()), "knfsd COMMIT: " + commit.Status);
            OpenNfsV3SetAttributesResult set = await client.Files.SetAttributesV3Async(file, new OpenNfsV3SetAttributes(mode: 0x180, sizeBytes: 2), null, ct).ConfigureAwait(false);
            V3Expect.True(set.IsSuccess && set.Wcc?.After?.SizeBytes == 2, "knfsd SETATTR: " + set.Status);

            OpenNfsV3CreatePathResult directory = await client.Directories.CreateDirectoryV3Async(root, fileName + "-d", ct).ConfigureAwait(false);
            V3Expect.True(directory.IsSuccess, "knfsd MKDIR: " + directory.Status);
            OpenNfsV3CreatePathResult link = await client.Directories.CreateSymbolicLinkV3Async(root, fileName + "-s", "h.txt", ct).ConfigureAwait(false);
            V3Expect.True(link.IsSuccess, "knfsd SYMLINK: " + link.Status);
            OpenNfsV3ReadLinkResult readLink = await client.Files.ReadLinkV3Async(link.ObjectFileHandle.ToArray(), ct).ConfigureAwait(false);
            V3Expect.True(readLink.IsSuccess && readLink.TargetPath == "h.txt", "knfsd READLINK: " + readLink.Status);
            OpenNfsV3LinkResult hard = await client.Directories.CreateHardLinkV3Async(file, root, fileName + "-h", ct).ConfigureAwait(false);
            V3Expect.True(hard.IsSuccess && hard.FileAttributes?.LinkCount == 2, "knfsd LINK: " + hard.Status);
            OpenNfsV3RenameResult rename = await client.Directories.RenameV3Async(root, fileName + "-h", root, fileName + "-r", ct).ConfigureAwait(false);
            V3Expect.True(rename.IsSuccess, "knfsd RENAME: " + rename.Status);

            OpenNfsV3ReadDirectoryResult list = await client.Directories.ReadDirectoryV3Async(root, 0, new byte[8], 8192, ct).ConfigureAwait(false);
            V3Expect.True(list.IsSuccess && list.Entries.Any(entry => entry.Name == fileName + "-r") && list.Entries.Any(entry => entry.Name == "h.txt"), "knfsd READDIR: " + list.Status);
            OpenNfsV3ReadDirectoryPlusResult plus = await client.Directories.ReadDirectoryPlusV3Async(root, 0, new byte[8], 8192, 65536, ct).ConfigureAwait(false);
            V3Expect.True(plus.IsSuccess && plus.Entries.Any(entry => entry.Name == fileName && entry.FileHandle.Length > 0), "knfsd READDIRPLUS: " + plus.Status);

            foreach (string name in new[] { fileName + "-r", fileName, fileName + "-s" })
            {
                OpenNfsV3DirectoryMutationResult remove = await client.Directories.RemoveFileV3Async(root, name, ct).ConfigureAwait(false);
                V3Expect.True(remove.IsSuccess, "knfsd REMOVE " + name + ": " + remove.Status);
            }

            OpenNfsV3DirectoryMutationResult rmdir = await client.Directories.RemoveDirectoryV3Async(root, fileName + "-d", ct).ConfigureAwait(false);
            V3Expect.True(rmdir.IsSuccess, "knfsd RMDIR: " + rmdir.Status);
        }
    }
}
