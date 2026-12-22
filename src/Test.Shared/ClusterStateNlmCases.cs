namespace Test.Shared
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// NLM v4 cases with two server instances in one process sharing an <see cref="InMemoryNfsStateStore"/>.
    /// </summary>
    internal static class ClusterStateNlmCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "NlmLockConflictAcrossInstances",
                    displayName: "NLM v4 (XNFS, RFC 1813): an exclusive lock through one instance is denied, tested, and released across instances",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: NlmLockConflictAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "NlmSharedLocksAcrossInstances",
                    displayName: "NLM v4: shared locks from two instances coexist and block an exclusive lock on either instance",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: NlmSharedLocksAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "NlmHonorsClusterGrace",
                    displayName: "NLM v4: during a cluster grace period a non-reclaim LOCK and TEST get LCK_DENIED_GRACE_PERIOD and a reclaim LOCK is accepted",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: NlmHonorsClusterGraceAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "NlmAndNfsV40ShareOneLockSpace",
                    displayName: "An NLM lock on one instance blocks an NFSv4.0 LOCK on another instance",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: NlmAndNfsV40ShareOneLockSpaceAsync),
            };
        }

        private static async Task NlmLockConflictAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);

            OpenNfsNlmV4Status first = await NlmLockAsync(node1, 0x7B000001, "host-a", 10, 0UL, 100UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(first == OpenNfsNlmV4Status.Granted, "host-a's exclusive lock through node 1 should be granted, got " + first + ".");
            Expect(store.LockCount == 1, "The granted NLM lock must be recorded in the shared store.");

            OpenNfsNlmV4Status second = await NlmLockAsync(node2, 0x7B000002, "host-b", 20, 50UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(second == OpenNfsNlmV4Status.Denied, "host-b's overlapping lock through node 2 must get LCK_DENIED, got " + second + ".");

            OpenNfsNlmV4Status test = await NlmTestAsync(node2, 0x7B000003, "host-b", 20, 0UL, 1UL, exclusive: false, cancellationToken).ConfigureAwait(false);
            Expect(test == OpenNfsNlmV4Status.Denied, "NLM TEST through node 2 must report node 1's lock, got " + test + ".");

            OpenNfsNlmV4Status disjoint = await NlmLockAsync(node2, 0x7B000004, "host-b", 20, 100UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(disjoint == OpenNfsNlmV4Status.Granted, "A non-overlapping lock through node 2 should be granted, got " + disjoint + ".");

            OpenNfsNlmV4Status unlock = await NlmUnlockAsync(node1, 0x7B000005, "host-a", 10, 0UL, 100UL, cancellationToken).ConfigureAwait(false);
            Expect(unlock == OpenNfsNlmV4Status.Granted, "UNLOCK through node 1 should succeed, got " + unlock + ".");

            OpenNfsNlmV4Status retry = await NlmLockAsync(node2, 0x7B000006, "host-b", 20, 50UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(retry == OpenNfsNlmV4Status.Granted, "After the UNLOCK, host-b's lock through node 2 should be granted, got " + retry + ".");
        }

        private static async Task NlmSharedLocksAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);

            OpenNfsNlmV4Status sharedA = await NlmLockAsync(node1, 0x7B000101, "host-a", 10, 0UL, 10UL, exclusive: false, reclaim: false, cancellationToken).ConfigureAwait(false);
            OpenNfsNlmV4Status sharedB = await NlmLockAsync(node2, 0x7B000102, "host-b", 20, 0UL, 10UL, exclusive: false, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(sharedA == OpenNfsNlmV4Status.Granted && sharedB == OpenNfsNlmV4Status.Granted, "Shared locks from two instances must coexist.");

            OpenNfsNlmV4Status exclusiveC = await NlmLockAsync(node1, 0x7B000103, "host-c", 30, 5UL, 1UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(exclusiveC == OpenNfsNlmV4Status.Denied, "An exclusive lock through node 1 must be denied by the shared locks, got " + exclusiveC + ".");

            OpenNfsNlmV4Status unlockA = await NlmUnlockAsync(node1, 0x7B000104, "host-a", 10, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(unlockA == OpenNfsNlmV4Status.Granted, "UNLOCK of host-a should succeed.");
            OpenNfsNlmV4Status exclusiveStillBlocked = await NlmLockAsync(node1, 0x7B000105, "host-c", 30, 5UL, 1UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(exclusiveStillBlocked == OpenNfsNlmV4Status.Denied, "host-b's shared lock on node 2 must still block the exclusive lock on node 1, got " + exclusiveStillBlocked + ".");
        }

        private static async Task NlmHonorsClusterGraceAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            OpenNfsNlmV4Status held = await NlmLockAsync(node1, 0x7B000201, "host-a", 10, 0UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(held == OpenNfsNlmV4Status.Granted, "Setup lock should be granted.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(store.LockCount == 0, "The failed instance's locks must be released from the store.");

            OpenNfsNlmV4Status graceLock = await NlmLockAsync(node2, 0x7B000202, "host-b", 20, 0UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(graceLock == OpenNfsNlmV4Status.DeniedGracePeriod, "A non-reclaim NLM LOCK during cluster grace must get LCK_DENIED_GRACE_PERIOD, got " + graceLock + ".");
            OpenNfsNlmV4Status graceTest = await NlmTestAsync(node2, 0x7B000203, "host-b", 20, 0UL, 10UL, exclusive: true, cancellationToken).ConfigureAwait(false);
            Expect(graceTest == OpenNfsNlmV4Status.DeniedGracePeriod, "NLM TEST during cluster grace must get LCK_DENIED_GRACE_PERIOD, got " + graceTest + ".");

            OpenNfsNlmV4Status reclaim = await NlmLockAsync(node2, 0x7B000204, "host-a", 10, 0UL, 10UL, exclusive: true, reclaim: true, cancellationToken).ConfigureAwait(false);
            Expect(reclaim == OpenNfsNlmV4Status.Granted, "host-a's reclaim LOCK on the surviving instance must be granted, got " + reclaim + ".");

            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            OpenNfsNlmV4Status afterGrace = await NlmLockAsync(node2, 0x7B000205, "host-b", 20, 0UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(afterGrace == OpenNfsNlmV4Status.Denied, "After grace the reclaimed lock must deny host-b, got " + afterGrace + ".");
        }

        private static async Task NlmAndNfsV40ShareOneLockSpaceAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            OpenNfsNlmV4Status held = await NlmLockAsync(node1, 0x7B000301, "host-a", 10, 0UL, 10UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(held == OpenNfsNlmV4Status.Granted, "Setup NLM lock should be granted.");

            ClusterStateV40Client client = new ClusterStateV40Client(node2, "cluster-mixed-b", new byte[] { 21, 21, 21, 21, 21, 21, 21, 21 });
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("b-open", 3U, 0U, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome locked = await client.LockAsync("b-open", open.StateId!, "b-lock", OpenNFS.Protocol.V40.Generated.nfs_lock_type4.WRITE_LT, 5UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(locked.Status == OpenNFS.Protocol.V40.Generated.nfsstat4.NFS4ERR_DENIED, "The NFSv4.0 LOCK on node 2 must be denied by the NLM lock on node 1, got " + locked.Status + ".");
        }
    }
}
