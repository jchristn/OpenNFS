namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// NFSv4.0 cases with two server instances in one process sharing an <see cref="InMemoryNfsStateStore"/>.
    /// </summary>
    internal static class ClusterStateV40Cases
    {
        private const uint AccessRead = 1U;
        private const uint AccessWrite = 2U;
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const uint DenyRead = 1U;
        private const uint DenyWrite = 2U;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "OpenUpgradeRace",
                    displayName: "RFC 7530 9.9: when two instances upgrade opens to conflicting shares at the same time, one is refused and its open stays as it was",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: OpenUpgradeRaceAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "BlockingLockDenied",
                    displayName: "RFC 7530 9.4: a blocking LOCK that conflicts on another instance gets NFS4ERR_DENIED with the holder, not NFS4ERR_DELAY",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: BlockingLockDeniedAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "LockHolderDescription",
                    displayName: "LOCK4denied names NFSv4.0 and 4.1 holders by client ID, NLM holders without one, and over NFSv4.1 no owner longer than a Linux client reads",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: LockHolderDescriptionAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "ShareDenyAcrossInstances",
                    displayName: "RFC 7530 9.9: an OPEN share deny held through one instance refuses a conflicting OPEN on another instance",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: ShareDenyAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "ByteRangeLockAcrossInstances",
                    displayName: "RFC 7530 16.10: a LOCK held through one instance refuses a conflicting LOCK and LOCKT on another instance",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: ByteRangeLockAcrossInstancesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "SeparateDefaultStoresStayIndependent",
                    displayName: "Servers with default state settings keep private in-memory stores, as before the state store existed",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: SeparateDefaultStoresStayIndependentAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "LeaseExpiryReleasesClusterState",
                    displayName: "RFC 7530 9.6.3: share reservations and locks of a client whose lease ended no longer block other instances",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: LeaseExpiryReleasesClusterStateAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "InstanceFailureClusterGraceAndReclaim",
                    displayName: "RFC 7530 9.6.2: an instance failure puts the cluster in grace; non-reclaim OPEN, LOCK, and LOCKT get NFS4ERR_GRACE and the client reclaims on the surviving instance",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: InstanceFailureClusterGraceAndReclaimAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "BadReclaimsRejected",
                    displayName: "RFC 7530 13.1.9: reclaims of state the client did not hold get NFS4ERR_RECLAIM_BAD and reclaims after grace get NFS4ERR_NO_GRACE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: BadReclaimsRejectedAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "UnusedReclaimRecordsDoNotSurviveNextGrace",
                    displayName: "RFC 7530 9.6.3.4.2: state not reclaimed in one grace period cannot be reclaimed in the next",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: UnusedReclaimRecordsDoNotSurviveNextGraceAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "StoreRecordsClientOwnership",
                    displayName: "The state store records which instance owns each NFSv4.0 client's state and its lease expiry",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: StoreRecordsClientOwnershipAsync),
            };
        }

        private static async Task ShareDenyAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-share-a", new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 });
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "cluster-share-b", new byte[] { 2, 2, 2, 2, 2, 2, 2, 2 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);

            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK, "Client A's OPEN with deny WRITE on node 1 should succeed, got " + openA.Status + ".");

            ClusterStateOpenOutcome writeB = await clientB.OpenAsync("b-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(writeB.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "A write OPEN on node 2 must be refused by node 1's deny WRITE, got " + writeB.Status + ".");

            ClusterStateOpenOutcome denyReadB = await clientB.OpenAsync("b-open", AccessRead, DenyRead, cancellationToken).ConfigureAwait(false);
            Expect(denyReadB.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "A deny READ OPEN on node 2 must be refused while node 1 reads, got " + denyReadB.Status + ".");

            ClusterStateOpenOutcome readB = await clientB.OpenAsync("b-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(readB.Status == nfsstat4.NFS4_OK, "A read OPEN without deny on node 2 is compatible and should succeed, got " + readB.Status + ".");

            nfsstat4 closeA = await clientA.CloseAsync("a-open", openA.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(closeA == nfsstat4.NFS4_OK, "CLOSE of client A's open should succeed, got " + closeA + ".");

            ClusterStateOpenOutcome writeAfterClose = await clientB.OpenAsync("b-open-2", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(writeAfterClose.Status == nfsstat4.NFS4_OK, "After node 1's CLOSE the write OPEN on node 2 should succeed, got " + writeAfterClose.Status + ".");
        }

        private static async Task ByteRangeLockAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-lock-a", new byte[] { 3, 3, 3, 3, 3, 3, 3, 3 });
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "cluster-lock-b", new byte[] { 4, 4, 4, 4, 4, 4, 4, 4 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);

            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && openB.Status == nfsstat4.NFS4_OK, "Both compatible OPENs should succeed.");

            ClusterStateLockOutcome lockA = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 0UL, 100UL, cancellationToken).ConfigureAwait(false);
            Expect(lockA.Status == nfsstat4.NFS4_OK, "Client A's write lock on node 1 should be granted, got " + lockA.Status + ".");

            ClusterStateLockOutcome lockB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITE_LT, 50UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(lockB.Status == nfsstat4.NFS4ERR_DENIED, "An overlapping write lock on node 2 must be denied, got " + lockB.Status + ".");
            Expect(
                lockB.Denied?.owner?.owner is byte[] deniedOwner && Encoding.UTF8.GetString(deniedOwner) == "a-lock"
                    && lockB.Denied.offset?.Value == 0UL && lockB.Denied.length?.Value == 100UL,
                "LOCK4denied must name client A's lock owner and range.");

            ClusterStateLockOutcome readB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.READ_LT, 99UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(readB.Status == nfsstat4.NFS4ERR_DENIED, "A read lock overlapping a write lock on another instance must be denied, got " + readB.Status + ".");

            ClusterStateLockOutcome testB = await clientB.LockTestAsync("b-lock", nfs_lock_type4.READ_LT, 10UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(testB.Status == nfsstat4.NFS4ERR_DENIED, "LOCKT on node 2 must report node 1's lock, got " + testB.Status + ".");

            ClusterStateLockOutcome disjointB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITE_LT, 100UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(disjointB.Status == nfsstat4.NFS4_OK, "A non-overlapping lock on node 2 should be granted, got " + disjointB.Status + ".");

            nfsstat4 unlockA = await clientA.UnlockAsync("a-lock", nfs_lock_type4.WRITE_LT, 0UL, 100UL, cancellationToken).ConfigureAwait(false);
            Expect(unlockA == nfsstat4.NFS4_OK, "LOCKU on node 1 should succeed, got " + unlockA + ".");

            ClusterStateLockOutcome retryB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITE_LT, 50UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(retryB.Status == nfsstat4.NFS4_OK, "After node 1's LOCKU the lock on node 2 should be granted, got " + retryB.Status + ".");
        }

        private static async Task SeparateDefaultStoresStayIndependentAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node1 = await CreateNodeAsync(null, "standalone-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(null, "standalone-2", cancellationToken).ConfigureAwait(false);
            Expect(!ReferenceEquals(node1.StateSettings.ResolvedStore, node2.StateSettings.ResolvedStore), "Each server must get a private default store.");
            Expect(node1.StateSettings.ResolvedStore is InMemoryNfsStateStore, "The default store must be the in-memory store.");
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "standalone-a", new byte[] { 5, 5, 5, 5, 5, 5, 5, 5 });
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "standalone-b", new byte[] { 6, 6, 6, 6, 6, 6, 6, 6 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyWrite, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && openB.Status == nfsstat4.NFS4_OK, "Unrelated servers must not see each other's share reservations.");

            ClusterStateV40Client clientC = new ClusterStateV40Client(node1, "standalone-c", new byte[] { 7, 7, 7, 7, 7, 7, 7, 7 });
            await clientC.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openC = await clientC.OpenAsync("c-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openC.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "Within one server the deny WRITE still refuses a writer, got " + openC.Status + ".");
        }

        private static async Task LeaseExpiryReleasesClusterStateAsync(CancellationToken cancellationToken)
        {
            TimeSpan lease = TimeSpan.FromSeconds(1);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken, lease).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken, lease).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-lease-a", new byte[] { 8, 8, 8, 8, 8, 8, 8, 8 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyWrite, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome lockA = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 0UL, 64UL, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && lockA.Status == nfsstat4.NFS4_OK, "Client A's open and lock on node 1 should succeed.");

            ClusterStateV40Client probe = new ClusterStateV40Client(node2, "cluster-lease-probe", new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
            await probe.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome probeOpen = await probe.OpenAsync("p-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(probeOpen.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "While client A's lease runs, node 2 must refuse the writer, got " + probeOpen.Status + ".");

            await Task.Delay(TimeSpan.FromMilliseconds(1700), cancellationToken).ConfigureAwait(false);

            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "cluster-lease-b", new byte[] { 10, 10, 10, 10, 10, 10, 10, 10 });
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openB.Status == nfsstat4.NFS4_OK, "After client A's lease ended its deny WRITE must not block node 2, got " + openB.Status + ".");
            ClusterStateLockOutcome lockB = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITE_LT, 0UL, 64UL, cancellationToken).ConfigureAwait(false);
            Expect(lockB.Status == nfsstat4.NFS4_OK, "After client A's lease ended its lock must not block node 2, got " + lockB.Status + ".");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.RemoveExpiredClientsAsync(cancellationToken).ConfigureAwait(false);
            string identityA = "nfs4.0:" + Convert.ToHexString(Encoding.UTF8.GetBytes("cluster-lease-a"));
            IReadOnlyList<NfsStateClient> recordsA = await store.FindClientsAsync(identityA, cancellationToken).ConfigureAwait(false);
            Expect(recordsA.Count == 0, "The expired client A must be gone from the store after the expiry sweep, found " + recordsA.Count + ".");
            Expect(store.OpenCount == 1 && store.LockCount == 1, "Only client B's open and lock may remain, found " + store.OpenCount + " opens and " + store.LockCount + " locks.");
            nfsstat4 renewA = await clientA.RenewAsync(cancellationToken).ConfigureAwait(false);
            Expect(renewA == nfsstat4.NFS4ERR_EXPIRED || renewA == nfsstat4.NFS4ERR_STALE_CLIENTID, "Client A's RENEW after its lease ended must fail, got " + renewA + ".");
        }

        private static async Task InstanceFailureClusterGraceAndReclaimAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-failover-a", new byte[] { 11, 11, 11, 11, 11, 11, 11, 11 });
            ClusterStateV40Client clientC = new ClusterStateV40Client(node2, "cluster-failover-c", new byte[] { 12, 12, 12, 12, 12, 12, 12, 12 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientC.ConnectAsync(cancellationToken).ConfigureAwait(false);

            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyWrite, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome lockA = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openC = await clientC.OpenAsync("c-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && lockA.Status == nfsstat4.NFS4_OK && openC.Status == nfsstat4.NFS4_OK, "Setup OPEN and LOCK calls should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMinutes(5));
            NfsGracePeriod grace = await coordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(grace.Reason == NfsGraceReason.InstanceFailed && grace.InstanceIds.Count == 1 && grace.InstanceIds[0] == "node-1", "The grace period must record the failed instance.");
            Expect(await coordinator.IsInGraceAsync(cancellationToken).ConfigureAwait(false), "The cluster must be in grace after an instance failure.");

            ClusterStateOpenOutcome graceOpen = await clientC.OpenAsync("c-open-2", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(graceOpen.Status == nfsstat4.NFS4ERR_GRACE, "A non-reclaim OPEN on the surviving instance must get NFS4ERR_GRACE, got " + graceOpen.Status + ".");
            ClusterStateLockOutcome graceLock = await clientC.LockAsync("c-open", openC.StateId!, "c-lock", nfs_lock_type4.READ_LT, 100UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(graceLock.Status == nfsstat4.NFS4ERR_GRACE, "A non-reclaim LOCK on the surviving instance must get NFS4ERR_GRACE, got " + graceLock.Status + ".");
            ClusterStateLockOutcome graceTest = await clientC.LockTestAsync("c-lock", nfs_lock_type4.READ_LT, 100UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(graceTest.Status == nfsstat4.NFS4ERR_GRACE, "LOCKT during grace must get NFS4ERR_GRACE, got " + graceTest.Status + ".");
            Expect(node2.Service.IsGracePeriodActive(), "The surviving instance must report the cluster grace period.");

            await clientA.FailOverAsync(node2, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome reclaimOpen = await clientA.ReclaimOpenAsync("a-open", AccessBoth, DenyWrite, cancellationToken).ConfigureAwait(false);
            Expect(reclaimOpen.Status == nfsstat4.NFS4_OK, "Client A must reclaim its open on the surviving instance, got " + reclaimOpen.Status + ".");
            ClusterStateLockOutcome reclaimLock = await clientA.LockAsync("a-open", reclaimOpen.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken, reclaim: true).ConfigureAwait(false);
            Expect(reclaimLock.Status == nfsstat4.NFS4_OK, "Client A must reclaim its lock on the surviving instance, got " + reclaimLock.Status + ".");

            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending the grace period should succeed.");
            ClusterStateV40Client clientD = new ClusterStateV40Client(node2, "cluster-failover-d", new byte[] { 13, 13, 13, 13, 13, 13, 13, 13 });
            await clientD.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome writerD = await clientD.OpenAsync("d-open", AccessWrite, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(writerD.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "The reclaimed deny WRITE must hold after grace, got " + writerD.Status + ".");
            ClusterStateOpenOutcome readerD = await clientD.OpenAsync("d-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(readerD.Status == nfsstat4.NFS4_OK, "A compatible OPEN after grace should succeed, got " + readerD.Status + ".");
            ClusterStateLockOutcome lockD = await clientD.LockAsync("d-open", readerD.StateId!, "d-lock", nfs_lock_type4.READ_LT, 5UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(lockD.Status == nfsstat4.NFS4ERR_DENIED, "The reclaimed lock must hold after grace, got " + lockD.Status + ".");
        }

        private static async Task BadReclaimsRejectedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-badreclaim-a", new byte[] { 14, 14, 14, 14, 14, 14, 14, 14 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome lockA = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.READ_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && lockA.Status == nfsstat4.NFS4_OK, "Setup OPEN and LOCK calls should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            await clientA.FailOverAsync(node2, cancellationToken).ConfigureAwait(false);

            ClusterStateOpenOutcome wrongAccess = await clientA.ReclaimOpenAsync("a-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(wrongAccess.Status == nfsstat4.NFS4ERR_RECLAIM_BAD, "Reclaiming different share access must get NFS4ERR_RECLAIM_BAD, got " + wrongAccess.Status + ".");
            ClusterStateOpenOutcome wrongOwner = await clientA.ReclaimOpenAsync("never-held", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(wrongOwner.Status == nfsstat4.NFS4ERR_RECLAIM_BAD, "Reclaiming with an open owner the client never had must get NFS4ERR_RECLAIM_BAD, got " + wrongOwner.Status + ".");

            ClusterStateV40Client stranger = new ClusterStateV40Client(node2, "cluster-badreclaim-stranger", new byte[] { 15, 15, 15, 15, 15, 15, 15, 15 });
            await stranger.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome strangerReclaim = await stranger.ReclaimOpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(strangerReclaim.Status == nfsstat4.NFS4ERR_RECLAIM_BAD, "A client that held nothing must get NFS4ERR_RECLAIM_BAD, got " + strangerReclaim.Status + ".");

            ClusterStateOpenOutcome goodReclaim = await clientA.ReclaimOpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(goodReclaim.Status == nfsstat4.NFS4_OK, "Reclaiming the open the client held must succeed, got " + goodReclaim.Status + ".");
            ClusterStateLockOutcome wrongLockOwner = await clientA.LockAsync("a-open", goodReclaim.StateId!, "never-locked", nfs_lock_type4.READ_LT, 0UL, 10UL, cancellationToken, reclaim: true).ConfigureAwait(false);
            Expect(wrongLockOwner.Status == nfsstat4.NFS4ERR_RECLAIM_BAD, "Reclaiming a lock with a lock owner the client never had must get NFS4ERR_RECLAIM_BAD, got " + wrongLockOwner.Status + ".");

            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending the grace period should succeed.");
            ClusterStateLockOutcome lateLock = await clientA.LockAsync("a-open", goodReclaim.StateId!, "a-lock", nfs_lock_type4.READ_LT, 0UL, 10UL, cancellationToken, reclaim: true).ConfigureAwait(false);
            Expect(lateLock.Status == nfsstat4.NFS4ERR_NO_GRACE, "A lock reclaim after grace must get NFS4ERR_NO_GRACE, got " + lateLock.Status + ".");
            ClusterStateOpenOutcome lateOpen = await clientA.ReclaimOpenAsync("a-open-late", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(lateOpen.Status == nfsstat4.NFS4ERR_NO_GRACE, "An open reclaim after grace must get NFS4ERR_NO_GRACE, got " + lateOpen.Status + ".");
            ClusterStateLockOutcome normalLock = await clientA.LockAsync("a-open", goodReclaim.StateId!, "a-lock", nfs_lock_type4.READ_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(normalLock.Status == nfsstat4.NFS4_OK, "A normal LOCK after grace should succeed, got " + normalLock.Status + ".");
        }

        private static async Task UnusedReclaimRecordsDoNotSurviveNextGraceAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-edge-a", new byte[] { 16, 16, 16, 16, 16, 16, 16, 16 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");

            DateTimeOffset now = DateTimeOffset.UtcNow;
            NfsClusterGraceCoordinator firstCoordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMilliseconds(50), () => now);
            _ = await firstCoordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(120), cancellationToken).ConfigureAwait(false);

            NfsClusterGraceCoordinator secondCoordinator = new NfsClusterGraceCoordinator(store);
            _ = await secondCoordinator.ReportInstanceRestartedAsync("node-3", cancellationToken: cancellationToken).ConfigureAwait(false);
            await clientA.FailOverAsync(node2, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome staleReclaim = await clientA.ReclaimOpenAsync("a-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(staleReclaim.Status == nfsstat4.NFS4ERR_RECLAIM_BAD, "State not reclaimed during the previous grace period must get NFS4ERR_RECLAIM_BAD, got " + staleReclaim.Status + ".");
        }

        private static async Task OpenUpgradeRaceAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-upgrade-a", new byte[8]);
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "cluster-upgrade-b", new byte[8]);
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && openB.Status == nfsstat4.NFS4_OK, "Setup OPENs should succeed.");

            // B upgrades between the check and the recording of A's upgrade.
            ClusterStateOpenOutcome? upgradeB = null;
            store.AfterNextOpenCheck = async () => upgradeB = await clientB.OpenAsync("b-open", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome upgradeA = await clientA.OpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(upgradeB?.Status == nfsstat4.NFS4_OK, "B's upgrade must succeed, got " + upgradeB?.Status + ".");
            Expect(upgradeA.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "A's upgrade to write must be refused, got " + upgradeA.Status + ".");

            Expect(await clientA.ReadAsync(openA.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false) == nfsstat4.NFS4_OK, "A's open must stay usable with its stateid.");
            Expect(await clientA.WriteAsync(openA.StateId!, 0UL, new byte[1], cancellationToken).ConfigureAwait(false) == nfsstat4.NFS4ERR_OPENMODE, "A's open must not have gained write access.");
            Expect(await clientB.CloseAsync("b-open", upgradeB!.StateId!, cancellationToken).ConfigureAwait(false) == nfsstat4.NFS4_OK, "B's CLOSE.");
            ClusterStateOpenOutcome again = await clientA.OpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(again.Status == nfsstat4.NFS4_OK, "A's upgrade must succeed once B closed, got " + again.Status + ".");
            Expect(again.StateId!.other!.AsSpan().SequenceEqual(openA.StateId!.other), "An upgrade keeps the stateid.");
            Expect(await clientA.CloseAsync("a-open", again.StateId!, cancellationToken).ConfigureAwait(false) == nfsstat4.NFS4_OK, "A's CLOSE.");
        }

        private static async Task BlockingLockDeniedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-blocking-a", new byte[8]);
            ClusterStateV40Client clientB = new ClusterStateV40Client(node2, "cluster-blocking-b", new byte[8]);
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await clientB.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome openB = await clientB.OpenAsync("b-open", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            _ = await clientA.LockAsync("a-open", openA.StateId!, "a-lock", nfs_lock_type4.WRITE_LT, 5UL, 10UL, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome blocked = await clientB.LockAsync("b-open", openB.StateId!, "b-lock", nfs_lock_type4.WRITEW_LT, 0UL, 20UL, cancellationToken).ConfigureAwait(false);
            Expect(blocked.Status == nfsstat4.NFS4ERR_DENIED, "Expected NFS4ERR_DENIED, got " + blocked.Status + ".");
            Expect(
                blocked.Denied!.offset!.Value == 5UL && blocked.Denied.length!.Value == 10UL && blocked.Denied.owner!.clientid!.Value == clientA.ClientId,
                "The refusal must name the lock in the way.");
        }

        private static Task LockHolderDescriptionAsync(CancellationToken cancellationToken)
        {
            byte[] handle = new byte[] { 0, 0, 0, 0, 0, 0, 0, 9, 1, 2, 3 };
            foreach (string caller in new[] { "nfs4:9", "nfs41:9" })
            {
                (ulong clientId, byte[] owner) = OpenNFS.Server.Internal.NfsLockHolderDescription.Create(new OpenNFS.Server.NfsLockOwner(caller, handle, 0));
                Expect(clientId == 9UL && owner.AsSpan().SequenceEqual(new byte[] { 1, 2, 3 }), caller + " gave client " + clientId + " and an owner of " + owner.Length + " bytes.");
            }

            (ulong nlmClientId, byte[] nlmOwner) = OpenNFS.Server.Internal.NfsLockHolderDescription.Create(new OpenNFS.Server.NfsLockOwner("host-a", Encoding.UTF8.GetBytes("12345@a-host-with-a-long-name"), 7));
            nlmOwner = OpenNFS.Server.Internal.NfsLockHolderDescription.Shorten(nlmOwner);
            Expect(nlmClientId == 0UL && Encoding.UTF8.GetString(nlmOwner) == "12345@a-host-with-a-", "An NLM holder has no client ID and over NFSv4.1 at most 20 owner bytes.");
            return Task.CompletedTask;
        }

        private static async Task StoreRecordsClientOwnershipAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client clientA = new ClusterStateV40Client(node1, "cluster-owner-a", new byte[] { 17, 17, 17, 17, 17, 17, 17, 17 });
            await clientA.ConnectAsync(cancellationToken).ConfigureAwait(false);
            string identity = "nfs4.0:" + Convert.ToHexString(Encoding.UTF8.GetBytes("cluster-owner-a"));
            IReadOnlyList<NfsStateClient> records = await store.FindClientsAsync(identity, cancellationToken).ConfigureAwait(false);
            Expect(records.Count == 1, "SETCLIENTID_CONFIRM must record the client in the store, found " + records.Count + ".");
            Expect(records[0].InstanceId == "node-1" && records[0].Protocol == "nfs4.0", "The record must name the owning instance and protocol.");
            Expect(records[0].ExpiresUtc is DateTimeOffset expires && expires > DateTimeOffset.UtcNow.AddMinutes(5), "The store lease must cover the client lease plus the refresh margin.");

            ClusterStateOpenOutcome openA = await clientA.OpenAsync("a-open", AccessRead, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(openA.Status == nfsstat4.NFS4_OK && store.OpenCount == 1, "The OPEN must be recorded in the store.");
            nfsstat4 close = await clientA.CloseAsync("a-open", openA.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(close == nfsstat4.NFS4_OK && store.OpenCount == 0, "The CLOSE must remove the open from the store before the reply.");
        }
    }
}
