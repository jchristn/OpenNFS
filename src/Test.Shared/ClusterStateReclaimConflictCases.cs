namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// NFS4ERR_RECLAIM_CONFLICT (RFC 7530 section 13.1.9.4): "The reclaim attempted by the client conflicts with a lock
    /// already held by another client." A fault-injecting store produces the states a consistent store never reaches.
    /// </summary>
    internal static class ClusterStateReclaimConflictCases
    {
        private const string SuiteId = "ClusterStateSuites";
        private const uint AccessRead = 1U;
        private const uint AccessWrite = 2U;
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const uint DenyWrite = 2U;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("ReclaimConflictWithLocalOpen", "RFC 7530 13.1.9.4: a reclaim OPEN that conflicts with an open reclaimed on the same instance gets NFS4ERR_RECLAIM_CONFLICT and advances the seqid", LocalConflictAsync),
                Create("ReclaimConflictWithOpenOnAnotherInstance", "RFC 7530 13.1.9.4: a reclaim OPEN that conflicts with an open held on another instance gets NFS4ERR_RECLAIM_CONFLICT", OtherInstanceConflictAsync),
                Create("ReclaimConflictReportedByStore", "RFC 7530 13.1.9.4: a share conflict the store reports for a reclaim OPEN gets NFS4ERR_RECLAIM_CONFLICT, leaves no state, and a retry succeeds", StoreReportedConflictAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> executeAsync)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: executeAsync);
        }

        private static async Task<ClusterStateV40Client> ConnectAsync(ClusterStateNode node, string name, byte seed, CancellationToken cancellationToken)
        {
            ClusterStateV40Client client = new ClusterStateV40Client(node, name, new byte[] { seed, seed, seed, seed, seed, seed, seed, seed });
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task LocalConflictAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            ClusterStateNode nodeA = await CreateNodeAsync(store, "reclaim-local-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "reclaim-local-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client first = await ConnectAsync(nodeA, "reclaim-local-first", 81, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client second = await ConnectAsync(nodeA, "reclaim-local-second", 82, cancellationToken).ConfigureAwait(false);
            Expect((await first.OpenAsync("f", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("reclaim-local-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            await first.FailOverAsync(nodeB, cancellationToken).ConfigureAwait(false);
            await second.FailOverAsync(nodeB, cancellationToken).ConfigureAwait(false);
            Expect((await first.ReclaimOpenAsync("f", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "The recorded reclaim should succeed.");

            store.ForgeReclaimRecords = true;
            uint before = second.PeekOpenSequence("s");
            ClusterStateOpenOutcome conflict = await second.ReclaimOpenAsync("s", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(conflict.Status == nfsstat4.NFS4ERR_RECLAIM_CONFLICT, "A reclaim of write access against a reclaimed deny WRITE must get NFS4ERR_RECLAIM_CONFLICT, got " + conflict.Status + ".");
            second.SetOpenSequence("s", before);
            ClusterStateOpenOutcome stale = await second.ReclaimOpenAsync("s", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(stale.Status == nfsstat4.NFS4ERR_BAD_SEQID, "RFC 7530 9.1.7: NFS4ERR_RECLAIM_CONFLICT advances the seqid, so reusing it must get NFS4ERR_BAD_SEQID, got " + stale.Status + ".");
            second.SetOpenSequence("s", before + 1U);
            ClusterStateOpenOutcome compatible = await second.ReclaimOpenAsync("s", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(compatible.Status == nfsstat4.NFS4_OK, "A compatible reclaim with the advanced seqid must succeed, got " + compatible.Status + ".");
        }

        private static async Task OtherInstanceConflictAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            ClusterStateNode nodeA = await CreateNodeAsync(store, "reclaim-remote-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "reclaim-remote-b", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeC = await CreateNodeAsync(store, "reclaim-remote-c", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client failed = await ConnectAsync(nodeA, "reclaim-remote-failed", 83, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client denier = await ConnectAsync(nodeC, "reclaim-remote-denier", 84, cancellationToken).ConfigureAwait(false);
            Expect((await denier.OpenAsync("d", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Setup OPEN on the third instance should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("reclaim-remote-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            await failed.FailOverAsync(nodeB, cancellationToken).ConfigureAwait(false);
            store.ForgeReclaimRecords = true;
            ClusterStateOpenOutcome conflict = await failed.ReclaimOpenAsync("w", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(conflict.Status == nfsstat4.NFS4ERR_RECLAIM_CONFLICT, "A reclaim of write access against a deny WRITE held on another instance must get NFS4ERR_RECLAIM_CONFLICT, got " + conflict.Status + ".");
        }

        private static async Task StoreReportedConflictAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore inner = new InMemoryNfsStateStore();
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(inner);
            ClusterStateNode nodeA = await CreateNodeAsync(store, "reclaim-store-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "reclaim-store-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(nodeA, "reclaim-store-client", 85, cancellationToken).ConfigureAwait(false);
            Expect((await client.OpenAsync("c", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("reclaim-store-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            await client.FailOverAsync(nodeB, cancellationToken).ConfigureAwait(false);
            store.InjectOpenConflicts(1);
            ClusterStateOpenOutcome conflict = await client.ReclaimOpenAsync("c", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(conflict.Status == nfsstat4.NFS4ERR_RECLAIM_CONFLICT, "A reclaim the store refuses must get NFS4ERR_RECLAIM_CONFLICT, got " + conflict.Status + ".");
            Expect(store.InjectedOpenConflicts == 1, "The injected conflict should have been consumed once.");
            Expect(inner.OpenCount == 0, "A refused reclaim must leave no open in the store, found " + inner.OpenCount + ".");

            ClusterStateOpenOutcome retry = await client.ReclaimOpenAsync("c", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(retry.Status == nfsstat4.NFS4_OK, "The retried reclaim must succeed once the store allows it, got " + retry.Status + ".");
            Expect(inner.OpenCount == 1, "The reclaimed open must be recorded, found " + inner.OpenCount + ".");
        }
    }
}
