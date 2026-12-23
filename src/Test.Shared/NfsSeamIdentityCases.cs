namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Compound;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsSeamSupport;

    /// <summary>
    /// Opaque-identity cases: open state, locks, and filehandles follow the host's stable identity rather than a path
    /// (RFC 7530 sections 9 and 16.24 for open and lock state, RFC 7530 section 4 / RFC 1813 section 4 for filehandles).
    /// </summary>
    internal static class NfsSeamIdentityCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "OpenStateSurvivesRenameOfFileAndParentV40",
                    displayName: "NFSv4.0: open state, a byte-range lock, and READ/WRITE through the open stateid survive renaming the file and its parent",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteOpenSurvivesRenameAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "UnlinkedOpenFileReadableUntilCloseV40",
                    displayName: "NFSv4.0: a file removed while open stays readable through its filehandle until CLOSE, then is NFS4ERR_STALE",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteUnlinkedWhileOpenAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "FileHandlesSurviveRenameV3",
                    displayName: "NFSv3: filehandles stay valid across renames, '.' and '..' come from the host, and moving a directory beneath itself is NFS3ERR_INVAL",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteV3RenameAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "FileIdSurvivesRenameAndMatchesAcrossVersions",
                    displayName: "NFSv3 and NFSv4.0 on a host without NfsPathInfo.FileId: a file keeps its fileid across renames of itself and its parent, and both versions report the same fileid",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteFileIdAcrossVersionsAsync),
            };
        }

        private static async Task ExecuteOpenSurvivesRenameAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfsPort);
            await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

            byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            OpenNfsV40CreateResult directory = await client.Directories.CreateDirectoryV40Async(rootHandle, "d", cancellationToken).ConfigureAwait(false);
            Require(directory.IsSuccess, "CREATE of directory 'd' failed: " + directory.Status);
            byte[] directoryHandle = directory.ObjectFileHandle.ToArray();

            ulong clientId = await EstablishClientAsync(client, "seam-rename", cancellationToken).ConfigureAwait(false);
            OpenNfsV40OpenResult open = await OpenAsync(client, directoryHandle, clientId, "rename-owner", "f", create: true, cancellationToken).ConfigureAwait(false);
            byte[] fileHandle = open.ObjectFileHandle.ToArray();
            OpenNfsV40StateId openStateId = open.StateId!;
            uint openSequence = 2U;
            if (open.RequiresConfirmation)
            {
                OpenNfsV40StateIdResult confirm = await client.Files.ConfirmOpenV40Async(fileHandle, openStateId, openSequence, cancellationToken).ConfigureAwait(false);
                Require(confirm.IsSuccess, "OPEN_CONFIRM failed: " + confirm.Status);
                openStateId = confirm.StateId!;
                openSequence++;
            }

            OpenNfsV40WriteResult firstWrite = await client.Files.WriteV40Async(fileHandle, openStateId, 0UL, OpenNfsWriteStability.FileSync, Encoding.ASCII.GetBytes("hello"), cancellationToken).ConfigureAwait(false);
            Require(firstWrite.IsSuccess, "WRITE before rename failed: " + firstWrite.Status);

            OpenNfsV40LockResult lockResult = await client.Locks.LockFromOpenV40Async(
                fileHandle, openStateId, openSequence, clientId, "rename-lock-owner", 1U, OpenNfsV40LockType.Write, 0UL, 5UL, reclaim: false, cancellationToken).ConfigureAwait(false);
            Require(lockResult.IsSuccess && lockResult.StateId is not null, "LOCK before rename failed: " + lockResult.Status);
            openSequence++;

            OpenNfsV40RenameResult renameFile = await client.Directories.RenameV40Async(directoryHandle, "f", directoryHandle, "g", cancellationToken).ConfigureAwait(false);
            Require(renameFile.IsSuccess, "RENAME f -> g failed: " + renameFile.Status);
            OpenNfsV40RenameResult renameParent = await client.Directories.RenameV40Async(rootHandle, "d", rootHandle, "e", cancellationToken).ConfigureAwait(false);
            Require(renameParent.IsSuccess, "RENAME d -> e failed: " + renameParent.Status);

            OpenNfsV40WriteResult secondWrite = await client.Files.WriteV40Async(fileHandle, openStateId, 5UL, OpenNfsWriteStability.FileSync, Encoding.ASCII.GetBytes("world"), cancellationToken).ConfigureAwait(false);
            Require(secondWrite.IsSuccess, "WRITE through the open stateid after renames failed: " + secondWrite.Status);

            COMPOUND4res read = await ExecuteRawAsync(client, new[] { PutFh(fileHandle), Read(openStateId, 0UL, 64U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(read.status, nfsstat4.NFS4_OK, "READ through the open stateid after renames");
            string readText = Encoding.ASCII.GetString(read.resarray![1].opread!.resok4!.data!);
            Require(string.Equals(readText, "helloworld", StringComparison.Ordinal), "Expected READ after renames to return 'helloworld', got '" + readText + "'.");

            OpenNfsV40LockResult conflicting = await client.Locks.TestV40Async(fileHandle, clientId, "other-owner", OpenNfsV40LockType.Write, 0UL, 5UL, cancellationToken).ConfigureAwait(false);
            Require(conflicting.Status == OpenNfsV40Status.Denied, "Expected LOCKT from another owner to see the lock after renames (NFS4ERR_DENIED), got " + conflicting.Status + ".");

            COMPOUND4res parent = await ExecuteRawAsync(client, new[] { PutFh(fileHandle), LookupParent() }, cancellationToken).ConfigureAwait(false);
            RequireStatus(parent.status, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from a regular file (RFC 7530 16.14.4)");
            OpenNfsV40CreateResult child = await client.Directories.CreateDirectoryV40Async(directoryHandle, "child", cancellationToken).ConfigureAwait(false);
            Require(child.IsSuccess, "CREATE of the renamed directory's child failed: " + child.Status);
            COMPOUND4res childParent = await ExecuteRawAsync(client, new[] { PutFh(child.ObjectFileHandle.ToArray()), LookupParent(), GetFh() }, cancellationToken).ConfigureAwait(false);
            RequireStatus(childParent.status, nfsstat4.NFS4_OK, "LOOKUPP from a directory inside the renamed directory");
            Require(childParent.resarray![2].opgetfh!.resok4!.@object!.Value!.SequenceEqual(directoryHandle), "Expected LOOKUPP to return the renamed parent's original filehandle.");
            COMPOUND4res grandParent = await ExecuteRawAsync(client, new[] { PutFh(directoryHandle), LookupParent(), GetFh() }, cancellationToken).ConfigureAwait(false);
            RequireStatus(grandParent.status, nfsstat4.NFS4_OK, "LOOKUPP from the renamed directory");
            Require(grandParent.resarray![2].opgetfh!.resok4!.@object!.Value!.SequenceEqual(rootHandle), "Expected LOOKUPP from the renamed directory to return the root filehandle from PUTROOTFH.");
            COMPOUND4res aboveRoot = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), LookupParent() }, cancellationToken).ConfigureAwait(false);
            RequireStatus(aboveRoot.status, nfsstat4.NFS4ERR_NOENT, "LOOKUPP from the export root (RFC 7530 16.14.4)");

            OpenNfsV40LookupResult lookupE = await client.Directories.LookupV40Async(rootHandle, "e", cancellationToken).ConfigureAwait(false);
            OpenNfsV40LookupResult lookupG = await client.Directories.LookupV40Async(lookupE.ObjectFileHandle.ToArray(), "g", cancellationToken).ConfigureAwait(false);
            Require(lookupE.ObjectFileHandle.ToArray().SequenceEqual(directoryHandle) && lookupG.ObjectFileHandle.ToArray().SequenceEqual(fileHandle), "Expected LOOKUP under the new names to return the original filehandles.");

            OpenNfsV40LockResult unlock = await client.Locks.UnlockV40Async(fileHandle, lockResult.StateId!, 2U, OpenNfsV40LockType.Write, 0UL, 5UL, cancellationToken).ConfigureAwait(false);
            Require(unlock.IsSuccess, "LOCKU after renames failed: " + unlock.Status);
            OpenNfsV40StateIdResult close = await client.Files.CloseV40Async(fileHandle, openStateId, openSequence, cancellationToken).ConfigureAwait(false);
            Require(close.IsSuccess, "CLOSE after renames failed: " + close.Status);

            string fileId = fileSystem.FindChild(fileSystem.FindChild(OpaqueIdentityReferenceFileSystem.RootId, "e")!, "g")!;
            IReadOnlyList<string> events = fileSystem.ReferenceEvents;
            Require(events.Contains("retain:" + fileId) && events.Contains("release:" + fileId), "Expected the open to retain the object and CLOSE to release it, saw: " + string.Join(", ", events) + ".");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task ExecuteUnlinkedWhileOpenAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string fileId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "u.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("keep-me"));
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfsPort);
            await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

            byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            ulong clientId = await EstablishClientAsync(client, "seam-unlink", cancellationToken).ConfigureAwait(false);
            OpenNfsV40OpenResult open = await OpenAsync(client, rootHandle, clientId, "unlink-owner", "u.txt", create: false, cancellationToken).ConfigureAwait(false);
            byte[] fileHandle = open.ObjectFileHandle.ToArray();
            OpenNfsV40StateId openStateId = open.StateId!;
            uint openSequence = 2U;
            if (open.RequiresConfirmation)
            {
                OpenNfsV40StateIdResult confirm = await client.Files.ConfirmOpenV40Async(fileHandle, openStateId, openSequence, cancellationToken).ConfigureAwait(false);
                Require(confirm.IsSuccess, "OPEN_CONFIRM failed: " + confirm.Status);
                openStateId = confirm.StateId!;
                openSequence++;
            }

            OpenNfsV40DirectoryMutationResult remove = await client.Directories.RemoveEntryV40Async(rootHandle, "u.txt", cancellationToken).ConfigureAwait(false);
            Require(remove.IsSuccess, "REMOVE of the open file failed: " + remove.Status);
            OpenNfsV40LookupResult lookupAfterRemove = await client.Directories.LookupV40Async(rootHandle, "u.txt", cancellationToken).ConfigureAwait(false);
            Require(lookupAfterRemove.Status == OpenNfsV40Status.NoEnt, "Expected the name to be gone after REMOVE, got " + lookupAfterRemove.Status + ".");

            COMPOUND4res read = await ExecuteRawAsync(client, new[] { PutFh(fileHandle), Read(openStateId, 0UL, 64U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(read.status, nfsstat4.NFS4_OK, "READ of the unlinked open file");
            Require(string.Equals(Encoding.ASCII.GetString(read.resarray![1].opread!.resok4!.data!), "keep-me", StringComparison.Ordinal), "Expected the unlinked open file to keep its data.");

            OpenNfsV40StateIdResult close = await client.Files.CloseV40Async(fileHandle, openStateId, openSequence, cancellationToken).ConfigureAwait(false);
            Require(close.IsSuccess, "CLOSE of the unlinked file failed: " + close.Status);
            Require(!fileSystem.Exists(fileId), "Expected the host to drop the unlinked object once the last open was closed.");

            COMPOUND4res readAfterClose = await ExecuteRawAsync(client, new[] { PutFh(fileHandle), Read(openStateId, 0UL, 64U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(readAfterClose.status, nfsstat4.NFS4ERR_STALE, "PUTFH of the unlinked file after CLOSE");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task ExecuteV3RenameAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(server, "0.0.0.0", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            await using OpenNfsClient client = CreateClient(nfsPort, mountPort, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
            Require(mount.IsSuccess, "MOUNT failed: " + mount.Status);
            byte[] rootHandle = mount.RootFileHandle.ToArray();
            OpenNfsV3CreatePathResult directory = await client.Directories.CreateDirectoryV3Async(rootHandle, "a", cancellationToken).ConfigureAwait(false);
            Require(directory.IsSuccess, "MKDIR failed: " + directory.Status);
            byte[] directoryHandle = directory.ObjectFileHandle.ToArray();
            OpenNfsV3CreatePathResult file = await client.Directories.CreateFileV3Async(directoryHandle, "x", true, cancellationToken).ConfigureAwait(false);
            Require(file.IsSuccess, "CREATE failed: " + file.Status);
            byte[] fileHandle = file.ObjectFileHandle.ToArray();

            OpenNfsV3RenameResult renameFile = await client.Directories.RenameV3Async(directoryHandle, "x", directoryHandle, "y", cancellationToken).ConfigureAwait(false);
            Require(renameFile.IsSuccess, "RENAME x -> y failed: " + renameFile.Status);
            OpenNfsV3RenameResult renameDirectory = await client.Directories.RenameV3Async(rootHandle, "a", rootHandle, "b", cancellationToken).ConfigureAwait(false);
            Require(renameDirectory.IsSuccess, "RENAME a -> b failed: " + renameDirectory.Status);

            OpenNfsV3WriteResult write = await client.Files.WriteV3Async(fileHandle, 0UL, OpenNfsWriteStability.FileSync, Encoding.ASCII.GetBytes("v3"), cancellationToken).ConfigureAwait(false);
            Require(write.IsSuccess, "WRITE through the pre-rename filehandle failed (expected no NFS3ERR_STALE): " + write.Status);

            OpenNfsV3LookupResult dotDot = await client.Directories.LookupV3Async(directoryHandle, "..", cancellationToken).ConfigureAwait(false);
            Require(dotDot.IsSuccess && dotDot.ObjectFileHandle.ToArray().SequenceEqual(rootHandle), "Expected LOOKUP '..' from the renamed directory to return the MOUNT root filehandle.");
            OpenNfsV3LookupResult dot = await client.Directories.LookupV3Async(directoryHandle, ".", cancellationToken).ConfigureAwait(false);
            Require(dot.IsSuccess && dot.ObjectFileHandle.ToArray().SequenceEqual(directoryHandle), "Expected LOOKUP '.' to return the directory's own filehandle.");
            OpenNfsV3LookupResult rootDotDot = await client.Directories.LookupV3Async(rootHandle, "..", cancellationToken).ConfigureAwait(false);
            Require(rootDotDot.IsSuccess && rootDotDot.ObjectFileHandle.ToArray().SequenceEqual(rootHandle), "Expected LOOKUP '..' at the export root to stay at the root.");

            OpenNfsV3CreatePathResult inner = await client.Directories.CreateDirectoryV3Async(directoryHandle, "inner", cancellationToken).ConfigureAwait(false);
            Require(inner.IsSuccess, "MKDIR inner failed: " + inner.Status);
            OpenNfsV3RenameResult intoItself = await client.Directories.RenameV3Async(rootHandle, "b", inner.ObjectFileHandle.ToArray(), "loop", cancellationToken).ConfigureAwait(false);
            Require(intoItself.Status == OpenNfsV3Status.InvalidArgument, "Expected moving a directory beneath itself to fail with NFS3ERR_INVAL (RFC 1813 3.3.14), got " + intoItself.Status + ".");

            OpenNfsV3CreatePathResult other = await client.Directories.CreateFileV3Async(directoryHandle, "z", true, cancellationToken).ConfigureAwait(false);
            OpenNfsV3RenameResult ontoSelf = await client.Directories.RenameV3Async(directoryHandle, "y", directoryHandle, "y", cancellationToken).ConfigureAwait(false);
            Require(other.IsSuccess && ontoSelf.IsSuccess, "Expected renaming an entry onto itself to succeed as a no-op, got " + ontoSelf.Status + ".");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task ExecuteFileIdAcrossVersionsAsync(CancellationToken cancellationToken)
        {
            // RFC 1813 2.5 and RFC 7530 5.8.2.21: the fileid identifies the object, so RENAME keeps it. The reference host
            // reports no NfsPathInfo.FileId, so this checks the server's fallback from the stable identity.
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            int nfs40Port = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(server, "0.0.0.0", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            await using OpenNfsTcpNfs40ServerHost host40 = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfs40Port);
            await using OpenNfsClient client = CreateClient(nfsPort, mountPort, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client40 = CreateClient(nfs40Port, 0, 0U, 0U);
            await client40.ConnectAsync(cancellationToken).ConfigureAwait(false);

            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
            Require(mount.IsSuccess, "MOUNT failed: " + mount.Status);
            byte[] rootHandle = mount.RootFileHandle.ToArray();
            OpenNfsV3CreatePathResult directory = await client.Directories.CreateDirectoryV3Async(rootHandle, "p", cancellationToken).ConfigureAwait(false);
            Require(directory.IsSuccess, "MKDIR failed: " + directory.Status);
            byte[] directoryHandle = directory.ObjectFileHandle.ToArray();
            OpenNfsV3CreatePathResult file = await client.Directories.CreateFileV3Async(directoryHandle, "f", true, cancellationToken).ConfigureAwait(false);
            Require(file.IsSuccess, "CREATE failed: " + file.Status);
            byte[] fileHandle = file.ObjectFileHandle.ToArray();
            ulong before = await ReadFileIdV3Async(client, fileHandle, cancellationToken).ConfigureAwait(false);

            OpenNfsV3RenameResult renameFile = await client.Directories.RenameV3Async(directoryHandle, "f", directoryHandle, "g", cancellationToken).ConfigureAwait(false);
            Require(renameFile.IsSuccess, "RENAME f -> g failed: " + renameFile.Status);
            OpenNfsV3RenameResult renameDirectory = await client.Directories.RenameV3Async(rootHandle, "p", rootHandle, "q", cancellationToken).ConfigureAwait(false);
            Require(renameDirectory.IsSuccess, "RENAME p -> q failed: " + renameDirectory.Status);

            ulong afterByHandle = await ReadFileIdV3Async(client, fileHandle, cancellationToken).ConfigureAwait(false);
            Require(afterByHandle == before, "Expected NFSv3 GETATTR through the old filehandle to keep fileid " + before + " after the renames, got " + afterByHandle + ".");
            OpenNfsV3LookupResult lookupQ = await client.Directories.LookupV3Async(rootHandle, "q", cancellationToken).ConfigureAwait(false);
            OpenNfsV3LookupResult lookupG = await client.Directories.LookupV3Async(lookupQ.ObjectFileHandle.ToArray(), "g", cancellationToken).ConfigureAwait(false);
            Require(lookupQ.IsSuccess && lookupG.IsSuccess, "LOOKUP under the new names failed: " + lookupQ.Status + ", " + lookupG.Status);
            ulong afterByName = await ReadFileIdV3Async(client, lookupG.ObjectFileHandle.ToArray(), cancellationToken).ConfigureAwait(false);
            Require(afterByName == before, "Expected NFSv3 GETATTR through the new name to keep fileid " + before + ", got " + afterByName + ".");

            byte[] root40 = (await client40.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            OpenNfsV40LookupResult lookupQ40 = await client40.Directories.LookupV40Async(root40, "q", cancellationToken).ConfigureAwait(false);
            Require(lookupQ40.IsSuccess, "NFSv4.0 LOOKUP q failed: " + lookupQ40.Status);
            OpenNfsV40LookupResult lookupG40 = await client40.Directories.LookupV40Async(lookupQ40.ObjectFileHandle.ToArray(), "g", cancellationToken).ConfigureAwait(false);
            Require(lookupG40.IsSuccess, "NFSv4.0 LOOKUP g failed: " + lookupG40.Status);
            ulong v40 = await ReadFileIdV40Async(client40, lookupG40.ObjectFileHandle.ToArray(), cancellationToken).ConfigureAwait(false);
            Require(v40 == before, "Expected NFSv4.0 GETATTR fileid to equal the NFSv3 fileid " + before + ", got " + v40 + ".");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task<ulong> ReadFileIdV3Async(OpenNfsClient client, byte[] handle, CancellationToken cancellationToken)
        {
            OpenNfsV3GetAttributesResult result = await client.Files.GetAttributesV3Async(handle, cancellationToken).ConfigureAwait(false);
            Require(result.IsSuccess && result.Attributes is not null, "NFSv3 GETATTR failed: " + result.Status);
            return result.Attributes!.FileId;
        }

        private static async Task<ulong> ReadFileIdV40Async(OpenNfsClient client, byte[] handle, CancellationToken cancellationToken)
        {
            const int AttributeWordBits = 32;
            int attribute = (int)Nfs40Constants.FATTR4_FILEID;
            uint[] mask = new uint[(attribute / AttributeWordBits) + 1];
            mask[attribute / AttributeWordBits] = 1U << (attribute % AttributeWordBits);
            XdrWriter writer = new XdrWriter();
            new GETATTR4args { attr_request = new bitmap4 { Value = mask } }.WriteTo(writer);
            COMPOUND4res result = await ExecuteRawAsync(client, new[] { PutFh(handle), new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_GETATTR, writer.ToArray()) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(result.status, nfsstat4.NFS4_OK, "NFSv4.0 GETATTR fileid");
            return BinaryPrimitives.ReadUInt64BigEndian(result.resarray![1].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
        }
    }
}
