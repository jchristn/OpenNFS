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
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Persistent filehandles (RFC 7530 section 4.2.2, RFC 8881 section 4.2.2): <see cref="DurableFileHandleProvider"/>
    /// keeps every handle naming one object across restarts, renames, and removals, survives a torn log and an unclean
    /// index, bounds memory, and compacts without reusing ids. Also the bounded digest map of the volatile default
    /// provider and removal tracking in <see cref="PersistentMappingHandleProvider"/>.
    /// </summary>
    internal static class DurableFileHandleCases
    {
        private const string ExportPath = "/export";
        private const string DeepSegment = "a-directory-name-long-enough-to-push-the-path-past-sixty-four-bytes";
        private const int SmallCache = 16;
        private const long SmallCompactionThreshold = 200;
        private const int CompactionHandleCount = 300;
        private const int CompactionRemovedCount = 260;
        private const int IndexCleanFlagOffset = 72;
        private const int IndexCleanFlagBytes = 8;
        private const int RecoveryHandleCount = 8;
        private const int DigestBoundCheckInterval = 4096;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("DurableHandlesSurviveRestart", "RFC 7530 4.2.2: a DurableFileHandleProvider handle, short or deep, resolves to the same object after the provider restarts, and is returned again for the same object", SurviveRestartAsync),
                Create("DurableHandlesFollowRename", "RFC 7530 4.2.2: a handle keeps naming its object after the object, or a directory above it, is renamed, also after a restart; a new object at the old path gets a new handle", FollowRenameAsync),
                Create("DurableHandlesStaleAfterRemoveOrReplace", "RFC 7530 4.2.2: after removal, or replacement by a rename, a handle is stale for good and is never issued for another object", StaleAfterRemoveAsync),
                Create("DurableStoreRecoversFromTornLogAndUncleanIndex", "A torn log tail is cut off, and a missing, unclean, or foreign index is rebuilt from the log, with every recorded handle intact", RecoverAsync),
                Create("DurableStoreBoundsMemoryAndCompacts", "The durable store's memory is bounded by its cache, dead records are compacted away, and handle ids are not reused after compaction or restart", BoundsAndCompactsAsync),
                Create("DurableStateDirectoryIsExclusive", "A second DurableFileHandleProvider on a state directory in use fails with InvalidOperationException and starts once the first is disposed", ExclusiveAsync),
                Create("IntrinsicDigestMapIsBounded", "IntrinsicHandleProvider remembers at most MaximumDigestTargets digest handles and reports its handles as volatile", IntrinsicBoundedAsync),
                Create("PersistentMappingDropsRemovedPaths", "PersistentMappingHandleProvider reports persistent handles, drops the handles of a removed path and the paths under it, and writes its file atomically", MappingDropsRemovedPathsAsync),
            };
        }

        internal static string CreateScratchDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), "OpenNFS.Tests", "onfs-state-durable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        internal static void DeleteScratchDirectory(string path)
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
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

        private static string Deep(string root, params string[] names)
        {
            List<string> parts = new List<string> { root, DeepSegment, DeepSegment + "-2" };
            parts.AddRange(names);
            return Path.Combine(parts.ToArray());
        }

        private static async Task<byte[]> HandleAsync(DurableFileHandleProvider provider, string sourcePath, CancellationToken cancellationToken)
        {
            return (await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, sourcePath), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
        }

        private static async Task<string?> ResolveAsync(DurableFileHandleProvider provider, byte[] handle, CancellationToken cancellationToken)
        {
            NfsFileHandleResolution resolution = (await provider.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(handle), cancellationToken)).ConfigureAwait(false)).Resolution;
            return resolution.Found ? resolution.Target!.SourcePath : null;
        }

        private static async Task SurviveRestartAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                string shortPath = Path.Combine(scratch, "s");
                string deepPath = Deep(scratch, "file.txt");
                byte[] shortHandle;
                byte[] deepHandle;
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state))
                {
                    shortHandle = await HandleAsync(provider, shortPath, cancellationToken).ConfigureAwait(false);
                    deepHandle = await HandleAsync(provider, deepPath, cancellationToken).ConfigureAwait(false);
                    Expect(shortHandle.Length == DurableFileHandleProvider.HandleLengthBytes && deepHandle.Length == DurableFileHandleProvider.HandleLengthBytes, "Every durable handle must be " + DurableFileHandleProvider.HandleLengthBytes + " bytes.");
                    Expect(System.Text.Encoding.UTF8.GetByteCount(deepPath) > IntrinsicHandleProvider.InlineHandleLimitBytes, "The deep path must be longer than an inline handle.");
                    Expect(provider.HandlesArePersistent, "DurableFileHandleProvider must report persistent handles.");
                }

                using (DurableFileHandleProvider restarted = new DurableFileHandleProvider(state))
                {
                    Expect(await ResolveAsync(restarted, shortHandle, cancellationToken).ConfigureAwait(false) == shortPath, "The short-path handle must resolve after a restart.");
                    Expect(await ResolveAsync(restarted, deepHandle, cancellationToken).ConfigureAwait(false) == deepPath, "The deep-path handle must resolve after a restart.");
                    Expect((await HandleAsync(restarted, deepPath, cancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(deepHandle), "The same object must get the same handle after a restart.");
                }
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static async Task FollowRenameAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                string file = Deep(scratch, "file.txt");
                string renamedFile = Deep(scratch, "renamed.txt");
                string directory = Path.Combine(scratch, DeepSegment);
                string movedDirectory = Path.Combine(scratch, "moved-" + DeepSegment);
                byte[] fileHandle;
                byte[] directoryHandle;
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state))
                {
                    fileHandle = await HandleAsync(provider, file, cancellationToken).ConfigureAwait(false);
                    directoryHandle = await HandleAsync(provider, directory, cancellationToken).ConfigureAwait(false);
                    await provider.PathRenamedAsync(new NfsFileHandlePathRenamedRequest(file, renamedFile, false, cancellationToken)).ConfigureAwait(false);
                    Expect(await ResolveAsync(provider, fileHandle, cancellationToken).ConfigureAwait(false) == renamedFile, "A file handle must follow its rename.");
                    byte[] newAtOldPath = await HandleAsync(provider, file, cancellationToken).ConfigureAwait(false);
                    Expect(!newAtOldPath.AsSpan().SequenceEqual(fileHandle), "A new object at the old path must get a different handle.");
                    Expect((await HandleAsync(provider, renamedFile, cancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(fileHandle), "A lookup at the new path must return the renamed object's handle.");

                    await provider.PathRenamedAsync(new NfsFileHandlePathRenamedRequest(directory, movedDirectory, false, cancellationToken)).ConfigureAwait(false);
                    string movedFile = Path.Combine(movedDirectory, DeepSegment + "-2", "renamed.txt");
                    Expect(await ResolveAsync(provider, fileHandle, cancellationToken).ConfigureAwait(false) == movedFile, "A handle under a renamed directory must follow it.");
                    Expect(await ResolveAsync(provider, directoryHandle, cancellationToken).ConfigureAwait(false) == movedDirectory, "The directory handle must follow the rename.");
                }

                using (DurableFileHandleProvider restarted = new DurableFileHandleProvider(state))
                {
                    string movedFile = Path.Combine(movedDirectory, DeepSegment + "-2", "renamed.txt");
                    Expect(await ResolveAsync(restarted, fileHandle, cancellationToken).ConfigureAwait(false) == movedFile, "The moved handle must still resolve after a restart.");
                    Expect(await ResolveAsync(restarted, directoryHandle, cancellationToken).ConfigureAwait(false) == movedDirectory, "The moved directory handle must still resolve after a restart.");
                }
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static async Task StaleAfterRemoveAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                string file = Deep(scratch, "file.txt");
                string other = Deep(scratch, "other.txt");
                string nested = Deep(scratch, "sub", "nested.txt");
                byte[] fileHandle;
                byte[] otherHandle;
                byte[] nestedHandle;
                byte[] recreated;
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state))
                {
                    fileHandle = await HandleAsync(provider, file, cancellationToken).ConfigureAwait(false);
                    otherHandle = await HandleAsync(provider, other, cancellationToken).ConfigureAwait(false);
                    nestedHandle = await HandleAsync(provider, nested, cancellationToken).ConfigureAwait(false);
                    await provider.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(file, cancellationToken)).ConfigureAwait(false);
                    Expect(await ResolveAsync(provider, fileHandle, cancellationToken).ConfigureAwait(false) is null, "A removed object's handle must be stale.");
                    recreated = await HandleAsync(provider, file, cancellationToken).ConfigureAwait(false);
                    Expect(!recreated.AsSpan().SequenceEqual(fileHandle), "A new object at a removed path must get a new handle.");
                    Expect(await ResolveAsync(provider, fileHandle, cancellationToken).ConfigureAwait(false) is null, "The removed object's handle must stay stale after the path is reused.");

                    await provider.PathRenamedAsync(new NfsFileHandlePathRenamedRequest(file, other, true, cancellationToken)).ConfigureAwait(false);
                    Expect(await ResolveAsync(provider, otherHandle, cancellationToken).ConfigureAwait(false) is null, "The handle of an object a rename replaced must be stale.");
                    Expect(await ResolveAsync(provider, recreated, cancellationToken).ConfigureAwait(false) == other, "The renamed object must keep its handle.");

                    await provider.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(Path.GetDirectoryName(nested)!, cancellationToken)).ConfigureAwait(false);
                    Expect(await ResolveAsync(provider, nestedHandle, cancellationToken).ConfigureAwait(false) is null, "A handle under a removed directory must be stale.");
                }

                using (DurableFileHandleProvider restarted = new DurableFileHandleProvider(state))
                {
                    Expect(await ResolveAsync(restarted, fileHandle, cancellationToken).ConfigureAwait(false) is null, "The removed object's handle must stay stale after a restart.");
                    Expect(await ResolveAsync(restarted, otherHandle, cancellationToken).ConfigureAwait(false) is null, "The replaced object's handle must stay stale after a restart.");
                    Expect(await ResolveAsync(restarted, nestedHandle, cancellationToken).ConfigureAwait(false) is null, "The handle under the removed directory must stay stale after a restart.");
                    Expect(await ResolveAsync(restarted, recreated, cancellationToken).ConfigureAwait(false) == other, "The renamed object's handle must resolve after a restart.");
                }
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static async Task RecoverAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                string logPath = Path.Combine(state, "handles.log");
                string indexPath = Path.Combine(state, "handles.idx");
                List<byte[]> handles = new List<byte[]>();
                List<string> paths = new List<string>();
                long cleanLength;
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state))
                {
                    for (int index = 0; index < RecoveryHandleCount; index++)
                    {
                        string path = Deep(scratch, "file-" + index + ".txt");
                        paths.Add(path);
                        handles.Add(await HandleAsync(provider, path, cancellationToken).ConfigureAwait(false));
                    }

                    cleanLength = provider.StoreLogLength;
                }

                // A crash in the middle of an append leaves a torn frame at the end of the log.
                using (FileStream log = new FileStream(logPath, FileMode.Append, FileAccess.Write))
                {
                    log.Write(new byte[] { 0, 0, 0, 40, 1, 2, 3, 4, 5, 6 });
                }

                await ExpectAllResolveAsync(state, handles, paths, "after a torn tail", cancellationToken).ConfigureAwait(false);
                Expect(new FileInfo(logPath).Length == cleanLength, "The torn tail must be cut off, leaving " + cleanLength + " bytes; found " + new FileInfo(logPath).Length + ".");

                // An index left unclean by a crash (its clean flag is cleared while the provider runs).
                using (FileStream index = new FileStream(indexPath, FileMode.Open, FileAccess.ReadWrite))
                {
                    index.Position = IndexCleanFlagOffset;
                    index.Write(new byte[IndexCleanFlagBytes]);
                }

                await ExpectAllResolveAsync(state, handles, paths, "after an unclean index", cancellationToken).ConfigureAwait(false);

                File.Delete(indexPath);
                await ExpectAllResolveAsync(state, handles, paths, "after the index was deleted", cancellationToken).ConfigureAwait(false);

                File.WriteAllBytes(indexPath, new byte[] { 1, 2, 3 });
                await ExpectAllResolveAsync(state, handles, paths, "after the index was overwritten", cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static async Task ExpectAllResolveAsync(string state, List<byte[]> handles, List<string> paths, string when, CancellationToken cancellationToken)
        {
            using DurableFileHandleProvider provider = new DurableFileHandleProvider(state);
            for (int index = 0; index < handles.Count; index++)
            {
                string? resolved = await ResolveAsync(provider, handles[index], cancellationToken).ConfigureAwait(false);
                Expect(resolved == paths[index], "Handle " + index + " must resolve " + when + "; got " + (resolved ?? "<stale>") + ".");
            }
        }

        private static async Task BoundsAndCompactsAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                List<byte[]> handles = new List<byte[]>();
                List<string> paths = new List<string>();
                HashSet<string> issued = new HashSet<string>(StringComparer.Ordinal);
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state, SmallCache, SmallCompactionThreshold))
                {
                    for (int index = 0; index < CompactionHandleCount; index++)
                    {
                        string path = Deep(scratch, "file-" + index + ".txt");
                        byte[] handle = await HandleAsync(provider, path, cancellationToken).ConfigureAwait(false);
                        paths.Add(path);
                        handles.Add(handle);
                        Expect(issued.Add(Convert.ToHexString(handle)), "Handle " + index + " repeats an earlier handle.");
                        Expect(provider.StoreCachedEntries <= provider.StoreMaximumCachedEntries, "The cache must stay within " + provider.StoreMaximumCachedEntries + " entries; found " + provider.StoreCachedEntries + ".");
                    }

                    for (int index = 0; index < CompactionRemovedCount; index++)
                    {
                        await provider.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(paths[index], cancellationToken)).ConfigureAwait(false);
                    }

                    Expect(provider.StoreCompactionCount >= 1, "Removing most handles must trigger a compaction.");
                    for (int index = 0; index < CompactionHandleCount; index++)
                    {
                        string? resolved = await ResolveAsync(provider, handles[index], cancellationToken).ConfigureAwait(false);
                        Expect(index < CompactionRemovedCount ? resolved is null : resolved == paths[index], "Handle " + index + " resolved to " + (resolved ?? "<stale>") + " after compaction.");
                    }

                    for (int index = 0; index < CompactionRemovedCount; index++)
                    {
                        byte[] again = await HandleAsync(provider, paths[index], cancellationToken).ConfigureAwait(false);
                        Expect(issued.Add(Convert.ToHexString(again)), "A handle issued after compaction must not reuse an earlier id.");
                    }
                }

                using (DurableFileHandleProvider restarted = new DurableFileHandleProvider(state, SmallCache, SmallCompactionThreshold))
                {
                    for (int index = CompactionRemovedCount; index < CompactionHandleCount; index++)
                    {
                        Expect(await ResolveAsync(restarted, handles[index], cancellationToken).ConfigureAwait(false) == paths[index], "Surviving handle " + index + " must resolve after compaction and restart.");
                    }

                    byte[] fresh = await HandleAsync(restarted, Deep(scratch, "fresh.txt"), cancellationToken).ConfigureAwait(false);
                    Expect(issued.Add(Convert.ToHexString(fresh)), "A handle issued after a restart must not reuse an earlier id.");
                }
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static Task ExclusiveAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                using (DurableFileHandleProvider first = new DurableFileHandleProvider(state))
                {
                    bool refused = false;
                    try
                    {
                        using DurableFileHandleProvider second = new DurableFileHandleProvider(state);
                    }
                    catch (InvalidOperationException)
                    {
                        refused = true;
                    }

                    Expect(refused, "A second provider on a state directory in use must fail with InvalidOperationException.");
                }

                using DurableFileHandleProvider reopened = new DurableFileHandleProvider(state);
                return Task.CompletedTask;
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }

        private static async Task IntrinsicBoundedAsync(CancellationToken cancellationToken)
        {
            IntrinsicHandleProvider provider = new IntrinsicHandleProvider();
            Expect(!provider.HandlesArePersistent, "IntrinsicHandleProvider must report volatile handles.");
            string root = Path.Combine(Path.GetTempPath(), DeepSegment);
            byte[] first = (await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, Path.Combine(root, "first")), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
            for (int index = 0; index < IntrinsicHandleProvider.MaximumDigestTargets + 10; index++)
            {
                _ = await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, Path.Combine(root, "entry-" + index)), cancellationToken)).ConfigureAwait(false);
                if (index % DigestBoundCheckInterval == 0)
                {
                    Expect(provider.RememberedDigestCount <= IntrinsicHandleProvider.MaximumDigestTargets, "The digest map exceeded its bound.");
                }
            }

            Expect(provider.RememberedDigestCount <= IntrinsicHandleProvider.MaximumDigestTargets, "The digest map must hold at most " + IntrinsicHandleProvider.MaximumDigestTargets + " entries; found " + provider.RememberedDigestCount + ".");
            NfsFileHandleResolution dropped = (await provider.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(first), cancellationToken)).ConfigureAwait(false)).Resolution;
            Expect(!dropped.Found, "The oldest digest handle must have been dropped once the map was full.");
        }

        private static async Task MappingDropsRemovedPathsAsync(CancellationToken cancellationToken)
        {
            string scratch = CreateScratchDirectory();
            try
            {
                string mapping = Path.Combine(scratch, "handles.json");
                string directory = Path.Combine(scratch, "dir");
                string file = Path.Combine(directory, "file.txt");
                string other = Path.Combine(scratch, "other.txt");
                PersistentMappingHandleProvider provider = new PersistentMappingHandleProvider(mapping);
                Expect(provider.HandlesArePersistent, "PersistentMappingHandleProvider must report persistent handles: its mapping survives restarts and follows renames.");
                byte[] fileHandle = (await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, file), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
                byte[] otherHandle = (await provider.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, other), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
                await provider.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(directory, cancellationToken)).ConfigureAwait(false);

                PersistentMappingHandleProvider restarted = new PersistentMappingHandleProvider(mapping);
                NfsFileHandleResolution removed = (await restarted.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(fileHandle), cancellationToken)).ConfigureAwait(false)).Resolution;
                Expect(!removed.Found, "The handle of a path under a removed directory must be stale, also after a restart.");
                NfsFileHandleResolution kept = (await restarted.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(otherHandle), cancellationToken)).ConfigureAwait(false)).Resolution;
                Expect(kept.Found && kept.Target!.SourcePath == other, "The handle of a path outside the removed directory must still resolve after a restart.");
                byte[] recreated = (await restarted.CreateAsync(new NfsCreateFileHandleRequest(new NfsFileHandleTarget(ExportPath, file), cancellationToken)).ConfigureAwait(false)).FileHandle.ToArray();
                Expect(!recreated.AsSpan().SequenceEqual(fileHandle), "A new object at a removed path must get a new handle.");
                Expect(!File.Exists(mapping + ".tmp"), "The mapping must be written atomically without leaving its temporary file.");
            }
            finally
            {
                DeleteScratchDirectory(scratch);
            }
        }
    }
}
