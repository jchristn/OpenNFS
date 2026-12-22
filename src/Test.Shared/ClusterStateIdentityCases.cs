namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Nlm;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// Cluster cases for hosts that implement <c>INfsObjectIdentity</c>: two instances over one shared opaque-identity
    /// file system, so file state in the store is keyed by the object's stable identity and never by a local path.
    /// </summary>
    internal static class ClusterStateIdentityCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "IdentityKeyedShareDenyAcrossInstances",
                    displayName: "Opaque-identity host: share reservations are stored under the object's identity and conflict across instances",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: IdentityKeyedShareDenyAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "IdentityKeyedLocksAcrossInstances",
                    displayName: "Opaque-identity host: byte-range locks are stored under the object's identity and conflict across instances",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: IdentityKeyedLocksAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "LeaseExpiryReleasesRetainedObject",
                    displayName: "Opaque-identity host: when a client's lease ends its state leaves the store and the retained object is released",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: LeaseExpiryReleasesRetainedObjectAsync),
            };
        }

        private static async Task<ClusterStateNode> CreateIdentityNodeAsync(
            OpaqueIdentityReferenceFileSystem fileSystem,
            string docsId,
            string notesId,
            INfsStateStore store,
            string instanceId,
            CancellationToken cancellationToken,
            TimeSpan? leaseWindow = null)
        {
            NfsStateSettings stateSettings = new NfsStateSettings { Store = store, InstanceId = instanceId };
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .UseLocking(new CapabilityAwareDictionaryNfsFileSystem(new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)))
                .AddExport("/", OpaqueIdentityReferenceFileSystem.RootId)
                .UseStateSettings(stateSettings)
                .Build();
            NfsFileHandle docsHandle = await server.CreateFileHandleAsync(
                new NfsFileHandleTarget("/", docsId, Identity(docsId)),
                cancellationToken).ConfigureAwait(false);
            NfsFileHandle notesHandle = await server.CreateFileHandleAsync(
                new NfsFileHandleTarget("/", notesId, Identity(notesId)),
                cancellationToken).ConfigureAwait(false);
            return new ClusterStateNode(
                server,
                stateSettings,
                new Nfs40CompoundService(server, leaseWindow, gracePeriodDuration: null, utcNow: null),
                new NlmV4Service(server),
                docsHandle,
                notesHandle);
        }

        private static NfsFileHandleIdentity Identity(string id)
        {
            return new NfsFileHandleIdentity(OpaqueIdentityReferenceFileSystem.IdentityScheme, id);
        }

        private static OpaqueIdentityReferenceFileSystem CreateFileSystem(out string docsId, out string notesId)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            docsId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "docs", NfsPathKind.Directory);
            notesId = fileSystem.Seed(docsId, "notes.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("identity"));
            return fileSystem;
        }

        private static async Task IdentityKeyedShareDenyAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = CreateFileSystem(out string docsId, out string notesId);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "identity-share-a", new byte[] { 31, 31, 31, 31, 31, 31, 31, 31 });
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "identity-share-b", new byte[] { 32, 32, 32, 32, 32, 32, 32, 32 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);

            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", 1U, 2U, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK, "Client A's OPEN on node 1 should succeed, got " + openA.Status + ".");

            string identityKey = NfsStateFileKeys.Create(Identity(notesId));
            Expect(identityKey.StartsWith("id|", StringComparison.Ordinal) && !identityKey.Contains(docsId + "/", StringComparison.Ordinal), "The identity key must be built from the identity only.");
            NfsStateOpenResult probe = await store.CheckOpenAsync(
                new NfsStateOpen("probe", identityKey, "probe|client", "probe", "probe-instance", 2U, 0U),
                NfsStateConflictScope.OtherInstances,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
            Expect(probe.ConflictKind == NfsStateConflictKind.ShareReservation && probe.ConflictingOpen!.FileKey == identityKey, "The store must hold client A's open under the object's identity key.");

            ClusterStateOpenOutcome writeB = await clientB.OpenAsync("b-open", 2U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(writeB.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "A write OPEN on node 2 must be refused by node 1's deny WRITE, got " + writeB.Status + ".");
            Expect(fileSystem.ReferenceEvents.Contains("retain:" + notesId), "The opened object must be retained.");
            RequireNoUnknownIds(fileSystem);
        }

        private static async Task IdentityKeyedLocksAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = CreateFileSystem(out string docsId, out string notesId);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "identity-lock-a", new byte[] { 33, 33, 33, 33, 33, 33, 33, 33 });
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "identity-lock-b", new byte[] { 34, 34, 34, 34, 34, 34, 34, 34 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", 3U, 0U, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && openB.Status == nfsstat4.NFS4_OK, "Both compatible OPENs should succeed.");

            ClusterStateLockOutcome lockA = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(lockA.Status == nfsstat4.NFS4_OK, "Client A's lock on node 1 should be granted, got " + lockA.Status + ".");
            ClusterStateLockOutcome lockB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITE_LT, 5UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(lockB.Status == nfsstat4.NFS4ERR_DENIED, "An overlapping lock on node 2 must be denied, got " + lockB.Status + ".");

            NfsStateLockResult probe = await store.TestLockAsync(
                new NfsStateLock(
                    NfsStateFileKeys.Create(Identity(notesId)),
                    "probe|client",
                    "probe-instance",
                    new NfsLockOwner("probe", new byte[] { 1 }, 1),
                    new NfsLockRange(0UL, 1UL),
                    exclusive: false),
                NfsStateConflictScope.OtherInstances,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
            Expect(!probe.Granted && probe.Conflict!.InstanceId == "node-1", "The store must hold client A's lock under the object's identity key.");
            RequireNoUnknownIds(fileSystem);
        }

        private static async Task LeaseExpiryReleasesRetainedObjectAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = CreateFileSystem(out string docsId, out string notesId);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            TimeSpan lease = TimeSpan.FromSeconds(1);
            ClusterStateNode node1 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-1", cancellationToken, lease).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateIdentityNodeAsync(fileSystem, docsId, notesId, store, "node-2", cancellationToken, lease).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "identity-lease-a", new byte[] { 35, 35, 35, 35, 35, 35, 35, 35 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", 3U, 2U, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK, "Client A's OPEN should succeed.");
            Expect(fileSystem.ReferenceEvents.Contains("retain:" + notesId), "The opened object must be retained.");

            await Task.Delay(TimeSpan.FromMilliseconds(1700), cancellationToken).ConfigureAwait(false);

            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "identity-lease-b", new byte[] { 36, 36, 36, 36, 36, 36, 36, 36 });
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome writeB = await clientB.OpenAsync("b-open", 2U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(writeB.Status == nfsstat4.NFS4_OK, "After client A's lease ended its deny WRITE must not block node 2, got " + writeB.Status + ".");

            ClusterStateV40Client clientC = new ClusterStateV40Client(node1, "identity-lease-c", new byte[] { 37, 37, 37, 37, 37, 37, 37, 37 });
            await clientC.ConnectAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<string> events = fileSystem.ReferenceEvents;
            Expect(events.Count(e => e == "release:" + notesId) == 1, "Node 1 must release its retained object once client A's lease ended, saw: " + string.Join(", ", events) + ".");
            RequireNoUnknownIds(fileSystem);
        }

        private static void RequireNoUnknownIds(OpaqueIdentityReferenceFileSystem fileSystem)
        {
            Expect(fileSystem.UnknownSourceIds.Count == 0, "The server passed source ids the host never issued: " + string.Join(", ", fileSystem.UnknownSourceIds) + ".");
        }
    }
}
