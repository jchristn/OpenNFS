namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Unit cases for state and handles that follow an object: <see cref="PersistentMappingHandleProvider"/> follows
    /// renames (RFC 7530 and RFC 8881 section 4.2.2), and <see cref="InMemoryNfsStateStore"/> answers whether a path is
    /// held and moves path-keyed state, recording the move for the other instances of a cluster.
    /// </summary>
    internal static class RetainedFileStateCases
    {
        private const string ExportPath = "/export";
        private const string InstanceId = "retained-instance";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create(
                    "PersistentMappingFollowsRenames",
                    "RFC 7530 4.2.2: a PersistentMappingHandleProvider handle keeps naming its object after the object or a directory above it is renamed, also after a restart, and a replaced object's handle is stale",
                    MappingFollowsRenamesAsync),
                Create(
                    "StateStoreMovesSourcePathState",
                    "InMemoryNfsStateStore reports opens and locks held under a source path, moves them with a rename, leaves identity keys alone, and records the move for other instances",
                    StoreMovesStateAsync),
            };
        }

        private static async Task MappingFollowsRenamesAsync(CancellationToken cancellationToken)
        {
            string scratch = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string mapping = Path.Combine(scratch, "handles.json");
                string directory = Path.Combine(scratch, "dir");
                string renamedDirectory = Path.Combine(scratch, "renamed-dir");
                string file = Path.Combine(directory, "file.txt");
                string movedFile = Path.Combine(renamedDirectory, "file.txt");
                string other = Path.Combine(scratch, "other.txt");
                PersistentMappingHandleProvider provider = new PersistentMappingHandleProvider(mapping);
                byte[] fileHandle = await CreateAsync(provider, file, cancellationToken).ConfigureAwait(false);
                byte[] otherHandle = await CreateAsync(provider, other, cancellationToken).ConfigureAwait(false);

                await provider.PathRenamedAsync(new NfsFileHandlePathRenamedRequest(directory, renamedDirectory, replacedDestination: false, cancellationToken)).ConfigureAwait(false);
                PersistentMappingHandleProvider restarted = new PersistentMappingHandleProvider(mapping);
                Expect(await ResolveAsync(restarted, fileHandle, cancellationToken).ConfigureAwait(false) == movedFile, "A handle must follow a rename of a directory above its object, also after a restart.");
                Expect((await CreateAsync(restarted, movedFile, cancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(fileHandle), "The object at its new path must keep its handle.");
                Expect(!(await CreateAsync(restarted, file, cancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(fileHandle), "A new object at the old path must get a new handle.");

                await restarted.PathRenamedAsync(new NfsFileHandlePathRenamedRequest(other, movedFile, replacedDestination: true, cancellationToken)).ConfigureAwait(false);
                Expect(await ResolveAsync(restarted, fileHandle, cancellationToken).ConfigureAwait(false) is null, "The handle of an object a rename replaced must be stale.");
                Expect(await ResolveAsync(restarted, otherHandle, cancellationToken).ConfigureAwait(false) == movedFile, "The renamed object's handle must name its new path.");
                Expect((await CreateAsync(restarted, movedFile, cancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(otherHandle), "The renamed object must keep its handle at its new path.");
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(scratch);
            }
        }

        private static async Task StoreMovesStateAsync(CancellationToken cancellationToken)
        {
            string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "onfs-state-store-move"));
            string directory = Path.Combine(root, "dir");
            string file = Path.Combine(directory, "file.txt");
            string movedFile = Path.Combine(root, "moved", "file.txt");
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            await store.UpsertClientAsync(new NfsStateClient("client-1", "identity-1", InstanceId, "nfs4.1", now.AddMinutes(1)), cancellationToken).ConfigureAwait(false);
            NfsStateOpenResult open = await store.TryAddOpenAsync(
                new NfsStateOpen("open-1", NfsStateFileKeys.Create(ExportPath, file), "client-1", "owner-1", InstanceId, 3U, 0U),
                NfsStateConflictScope.OtherInstances,
                now,
                cancellationToken).ConfigureAwait(false);
            Expect(open.Succeeded, "The open must be recorded.");
            NfsStateOpenResult identityOpen = await store.TryAddOpenAsync(
                new NfsStateOpen("open-2", NfsStateFileKeys.Create(new NfsFileHandleIdentity("test", "object-1")), "client-1", "owner-1", InstanceId, 1U, 0U),
                NfsStateConflictScope.OtherInstances,
                now,
                cancellationToken).ConfigureAwait(false);
            Expect(identityOpen.Succeeded, "The identity-keyed open must be recorded.");
            Expect(await store.HasStateForSourcePathAsync(file, cancellationToken).ConfigureAwait(false), "The store must report the open under its source path.");

            await store.MoveSourcePathStateAsync(directory, Path.Combine(root, "moved"), InstanceId, cancellationToken).ConfigureAwait(false);
            Expect(!await store.HasStateForSourcePathAsync(file, cancellationToken).ConfigureAwait(false), "After the move nothing may be held under the old path.");
            Expect(await store.HasStateForSourcePathAsync(movedFile, cancellationToken).ConfigureAwait(false), "After the move the open must be held under the new path.");
            Expect(store.OpenCount == 2, "The move must keep both opens, got " + store.OpenCount + ".");

            IReadOnlyList<NfsStateSourcePathMove> moves = await store.GetSourcePathMovesAsync(0L, cancellationToken).ConfigureAwait(false);
            Expect(moves.Count == 1 && moves[0].Sequence == 1L && moves[0].InstanceId == InstanceId && moves[0].FromSourcePath == directory, "The move must be recorded once with sequence 1.");
            Expect((await store.GetSourcePathMovesAsync(1L, cancellationToken).ConfigureAwait(false)).Count == 0, "No move may follow the last one read.");
        }

        private static async Task<byte[]> CreateAsync(PersistentMappingHandleProvider provider, string path, CancellationToken cancellationToken)
        {
            return (await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, path), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
        }

        private static async Task<string?> ResolveAsync(PersistentMappingHandleProvider provider, byte[] handle, CancellationToken cancellationToken)
        {
            NfsFileHandleResolution resolution = (await provider.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(handle), cancellationToken)).ConfigureAwait(false)).Resolution;
            return resolution.Found ? resolution.Target!.SourcePath : null;
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: LocalFileSystemSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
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
