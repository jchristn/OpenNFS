namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1: a file a client holds open continues to exist until its last CLOSE (RFC 8881 sections 18.25 and 18.26),
    /// and the server must not make the filehandle of an object that still exists stale (section 4.2.3). After a RENAME
    /// replaces the open file, or a REMOVE removes it, READ, WRITE, GETATTR, and CLOSE through its handle and open
    /// stateid succeed; after the CLOSE the handle is NFS4ERR_STALE. In a cluster, an open held through another instance
    /// (found through the shared <see cref="INfsStateStore"/>) also keeps the file.
    /// </summary>
    internal static class RetainedOpenFileV41Cases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const string WindowsSkipReason = "LocalNfsFileSystem keeps removed open files only on Linux and macOS.";
        private const int AttributeWordBits = 32;
        private const uint ReadCount = 4096U;
        private const int OpenResultIndex = 2;
        private const int OpenHandleIndex = 3;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            string? skipReason = OperatingSystem.IsWindows() ? WindowsSkipReason : null;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41OpenFileReplacedByRenameUsableUntilCloseDurable",
                    displayName: "RFC 8881 18.26, 18.25, 4.2.3 (DurableFileHandleProvider): after RENAME replaces an open file, READ, WRITE, GETATTR and CLOSE through its handle succeed and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: cancellationToken => ReplacedByRenameAsync(RetainedOpenFileProviderKind.Durable, cancellationToken)),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41OpenFileReplacedByRenameUsableUntilClosePersistentMapping",
                    displayName: "RFC 8881 18.26, 18.25, 4.2.3 (PersistentMappingHandleProvider): after RENAME replaces an open file, READ, WRITE, GETATTR and CLOSE through its handle succeed and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: cancellationToken => ReplacedByRenameAsync(RetainedOpenFileProviderKind.PersistentMapping, cancellationToken)),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41OpenFileRemovedUsableUntilClose",
                    displayName: "RFC 8881 18.25, 4.2.3: after REMOVE of an open file its name is gone, READ, WRITE, GETATTR and CLOSE through its handle succeed, and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: RemovedAsync),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41OpenThroughAnotherInstanceKeepsRemovedFile",
                    displayName: "RFC 8881 18.25 with a shared INfsStateStore: REMOVE through one instance of a file a client holds open through another instance keeps the file until that client's CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: OpenThroughAnotherInstanceAsync),
            };
        }

        private static async Task ReplacedByRenameAsync(RetainedOpenFileProviderKind kind, CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(kind);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress));
            await using Nfs41WireTestClient client = await ConnectAsync(server, "retained-41-rename-" + kind, cancellationToken).ConfigureAwait(false);
            RetainedOpenFileV41Open opened = await OpenAsync(client, cancellationToken).ConfigureAwait(false);
            byte[] handle = opened.Handle;
            stateid4 stateId = opened.StateId;
            ulong fileIdBefore = await ReadUInt64Async(client, handle, (uint)Nfs41Constants.FATTR4_FILEID, cancellationToken).ConfigureAwait(false);

            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Rename(RetainedOpenFileFixture.ReplacementFileName, RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "RENAME of another file over the open file");
            Expect(File.ReadAllText(fixture.OpenFilePath) == RetainedOpenFileFixture.ReplacementContent, "The open file's name must now hold the replacement file.");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The replaced open file must be kept, got " + fixture.FileSystem.RetainedFileCount + " kept files.");

            await ExpectUsableAsync(client, fixture, handle, stateId, fileIdBefore, cancellationToken).ConfigureAwait(false);

            COMPOUND4res lookup = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(RetainedOpenFileFixture.OpenFileName), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(lookup, nfsstat4.NFS4_OK, "LOOKUP of the replaced name");
            byte[] newHandle = lookup.resarray![3].opgetfh!.resok4!.@object!.Value!;
            Expect(!newHandle.AsSpan().SequenceEqual(handle), "The file that took the name must have its own handle.");
            Expect(await ReadTextAsync(client, newHandle, Nfs41WireOps.Anonymous(), cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.ReplacementContent, "The new handle must read the replacement file.");

            await CloseAndExpectStaleAsync(client, fixture, handle, stateId, cancellationToken).ConfigureAwait(false);
        }

        private static async Task RemovedAsync(CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(RetainedOpenFileProviderKind.Durable);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress));
            await using Nfs41WireTestClient client = await ConnectAsync(server, "retained-41-remove", cancellationToken).ConfigureAwait(false);
            RetainedOpenFileV41Open opened = await OpenAsync(client, cancellationToken).ConfigureAwait(false);
            byte[] handle = opened.Handle;
            stateid4 stateId = opened.StateId;
            ulong fileIdBefore = await ReadUInt64Async(client, handle, (uint)Nfs41Constants.FATTR4_FILEID, cancellationToken).ConfigureAwait(false);

            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "REMOVE of the open file");
            Expect(!File.Exists(fixture.OpenFilePath), "REMOVE must remove the open file's name.");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOENT,
                "LOOKUP of the removed name");

            await ExpectUsableAsync(client, fixture, handle, stateId, fileIdBefore, cancellationToken).ConfigureAwait(false);
            await CloseAndExpectStaleAsync(client, fixture, handle, stateId, cancellationToken).ConfigureAwait(false);
        }

        private static async Task OpenThroughAnotherInstanceAsync(CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(RetainedOpenFileProviderKind.Durable);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            NfsStateSettings first = new NfsStateSettings { Store = store, InstanceId = "retained-node-1" };
            NfsStateSettings second = new NfsStateSettings { Store = store, InstanceId = "retained-node-2" };
            await using Nfs41WireTestServer remover = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress, first));
            await using Nfs41WireTestServer holder = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress, second));
            await using Nfs41WireTestClient holderClient = await ConnectAsync(holder, "retained-41-holder", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient removerClient = await ConnectAsync(remover, "retained-41-remover", cancellationToken).ConfigureAwait(false);
            RetainedOpenFileV41Open opened = await OpenAsync(holderClient, cancellationToken).ConfigureAwait(false);
            byte[] handle = opened.Handle;
            stateid4 stateId = opened.StateId;
            Expect(await store.HasStateForSourcePathAsync(fixture.OpenFilePath, cancellationToken).ConfigureAwait(false), "The open through the holding instance must be recorded in the shared store.");

            Nfs41WireAssert.Final(
                await removerClient.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "REMOVE through the other instance");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The removing instance must keep a file another instance's client holds open.");
            Nfs41WireAssert.Final(
                await removerClient.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh()).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "PUTFH of the kept file's handle through the removing instance");

            Nfs41WireAssert.Final(
                await holderClient.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(stateId)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "CLOSE through the holding instance");
            Expect(!await store.HasStateForSourcePathAsync(fixture.OpenFilePath, cancellationToken).ConfigureAwait(false), "The CLOSE must remove the open from the shared store.");

            // The removing instance re-checks the store after each request it handles.
            Nfs41WireAssert.Final(
                await removerClient.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh()).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "a request through the removing instance");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "The removing instance must release the kept file once the store holds no open for it.");
            Nfs41WireAssert.Final(
                await removerClient.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh()).ConfigureAwait(false),
                nfsstat4.NFS4ERR_STALE,
                "PUTFH of the released file's handle");
        }

        private static async Task ExpectUsableAsync(Nfs41WireTestClient client, RetainedOpenFileFixture fixture, byte[] handle, stateid4 stateId, ulong fileIdBefore, CancellationToken cancellationToken)
        {
            Expect(await ReadTextAsync(client, handle, stateId, cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.OriginalContent, "READ through the open file's handle must read its original content.");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutFh(handle),
                    Nfs41WireOps.Write(stateId, 0UL, Encoding.UTF8.GetBytes(RetainedOpenFileFixture.OverwrittenPrefix), stable_how4.FILE_SYNC4)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "WRITE through the open file's handle");
            string expected = RetainedOpenFileFixture.OverwrittenPrefix + RetainedOpenFileFixture.OriginalContent.Substring(RetainedOpenFileFixture.OverwrittenPrefix.Length);
            Expect(await ReadTextAsync(client, handle, stateId, cancellationToken).ConfigureAwait(false) == expected, "READ after the WRITE must return the written bytes.");
            Expect(!File.Exists(fixture.OpenFilePath) || File.ReadAllText(fixture.OpenFilePath) == RetainedOpenFileFixture.ReplacementContent, "The WRITE must not reach the file that now has the name.");

            ulong fileIdAfter = await ReadUInt64Async(client, handle, (uint)Nfs41Constants.FATTR4_FILEID, cancellationToken).ConfigureAwait(false);
            Expect(fileIdAfter == fileIdBefore, "GETATTR fileid of the kept file must not change; it went from " + fileIdBefore + " to " + fileIdAfter + ".");
            ulong size = await ReadUInt64Async(client, handle, (uint)Nfs41Constants.FATTR4_SIZE, cancellationToken).ConfigureAwait(false);
            Expect(size == (ulong)RetainedOpenFileFixture.OriginalContent.Length, "GETATTR size of the kept file must be " + RetainedOpenFileFixture.OriginalContent.Length + ", got " + size + ".");
        }

        private static async Task CloseAndExpectStaleAsync(Nfs41WireTestClient client, RetainedOpenFileFixture fixture, byte[] handle, stateid4 stateId, CancellationToken cancellationToken)
        {
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(stateId)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "CLOSE through the kept file's handle");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "The kept file must be released after its last CLOSE.");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh()).ConfigureAwait(false),
                nfsstat4.NFS4ERR_STALE,
                "PUTFH of the kept file's handle after its last CLOSE");
        }

        private static async Task<RetainedOpenFileV41Open> OpenAsync(Nfs41WireTestClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res open = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(
                    RetainedOpenFileFixture.OpenFileName,
                    (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH,
                    (uint)Nfs41Constants.OPEN4_SHARE_DENY_NONE,
                    Encoding.UTF8.GetBytes("retained-owner"),
                    create: false,
                    createmode4.UNCHECKED4,
                    verifier: null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(open, nfsstat4.NFS4_OK, "OPEN of the file");
            stateid4 stateId = open.resarray![OpenResultIndex].opopen!.resok4!.stateid!;
            byte[] handle = open.resarray![OpenHandleIndex].opgetfh!.resok4!.@object!.Value!;
            return new RetainedOpenFileV41Open(handle, stateId);
        }

        private static async Task<string> ReadTextAsync(Nfs41WireTestClient client, byte[] handle, stateid4 stateId, CancellationToken cancellationToken)
        {
            COMPOUND4res read = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(stateId, 0UL, ReadCount)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ");
            return Encoding.UTF8.GetString(read.resarray![2].opread!.resok4!.data!);
        }

        private static async Task<ulong> ReadUInt64Async(Nfs41WireTestClient client, byte[] handle, uint attribute, CancellationToken cancellationToken)
        {
            uint[] words = new uint[(attribute / AttributeWordBits) + 1];
            words[attribute / AttributeWordBits] = 1U << (int)(attribute % AttributeWordBits);
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetAttr(words)).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR " + attribute);
            return BinaryPrimitives.ReadUInt64BigEndian(result.resarray![2].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
