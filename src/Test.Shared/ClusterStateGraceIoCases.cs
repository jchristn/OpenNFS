namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// READ, WRITE, and SETATTR of size during a grace period (RFC 7530 section 9.6.2, RFC 8881 section 8.4.2): refused
    /// with NFS4ERR_GRACE (NFSv4.0) or NFS3ERR_JUKEBOX (NFSv3) only when a lock or share reservation that may still be
    /// reclaimed could conflict, and served otherwise.
    /// </summary>
    internal static class ClusterStateGraceIoCases
    {
        private const string SuiteId = "ClusterStateSuites";
        private const uint AccessRead = 1U;
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const uint DenyRead = 1U;
        private const uint DenyWrite = 2U;
        private const int FirstAssignedPort = 21320;
        private const int LastAssignedPort = 21339;
        private static int _NextPortOffset;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("GraceIoRefusedOnlyWhereReclaimableLockOverlaps", "RFC 7530 9.6.2: during grace, NFSv4.0 READ, WRITE, and SETATTR of size get NFS4ERR_GRACE only where a reclaimable exclusive lock overlaps", ReclaimableExclusiveLockAsync),
                Create("GraceIoSharedReclaimableLockRefusesOnlyWrites", "RFC 7530 9.6.2: a reclaimable shared lock refuses overlapping WRITE but not READ", ReclaimableSharedLockAsync),
                Create("GraceIoRefusedByReclaimableShareDeny", "RFC 7530 9.6.2: a reclaimable deny READ refuses READ; a reclaimable deny WRITE refuses NFSv3 WRITE but not READ", ReclaimableShareDenyAsync),
                Create("GraceIoOfReclaimingClientIsServed", "RFC 7530 9.6.2: the reclaiming client's own records never refuse its I/O; other clients stay refused until grace ends", ReclaimingClientAsync),
                Create("GraceIoRefusedByReclaimableNlmLock", "RFC 7530 9.6.2 with NLM: a reclaimable NLM lock refuses overlapping NFSv4.0 READ and NFSv3 WRITE and SETATTR of size (NFS3ERR_JUKEBOX), except from its own host", ReclaimableNlmLockAsync),
                Create("GraceIoStoreWithoutRecordsRefusesAll", "A store that does not implement HasReclaimableConflictAsync refuses all I/O during grace (the interface default) and none after", StoreWithoutRecordsAsync),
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

        private static void ExpectStatus(nfsstat4 actual, nfsstat4 expected, string what)
        {
            Expect(actual == expected, what + ": expected " + expected + ", got " + actual + ".");
        }

        private static async Task ReclaimableExclusiveLockAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-io-a", cancellationToken, attributeMutation: true).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-io-b", cancellationToken, attributeMutation: true).ConfigureAwait(false);
            ClusterStateV40Client holder = await ConnectAsync(nodeA, "grace-io-holder", 61, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-io-other", 62, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome holderOpen = await holder.OpenAsync("h", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(holderOpen.Status == nfsstat4.NFS4_OK && otherOpen.Status == nfsstat4.NFS4_OK, "Setup OPENs should succeed.");
            Expect((await holder.LockAsync("h", holderOpen.StateId!, "hl", nfs_lock_type4.WRITE_LT, 100UL, 10UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Holder LOCK should be granted.");
            stateid4 stateId = otherOpen.StateId!;
            ExpectStatus(await other.WriteAsync(stateId, 200UL, Encoding.ASCII.GetBytes("tail"), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE before grace");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("grace-io-a", cancellationToken: cancellationToken).ConfigureAwait(false);

            ExpectStatus(await other.ReadAsync(stateId, 104UL, 2U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ inside the reclaimable exclusive lock");
            ExpectStatus(await other.ReadAsync(stateId, 90UL, 11U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ that reaches the first locked byte");
            ExpectStatus(await other.ReadAsync(stateId, 0UL, 100U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ that ends before the lock");
            ExpectStatus(await other.ReadAsync(stateId, 110UL, 50U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ that starts after the lock");
            ExpectStatus(await other.WriteAsync(stateId, 109UL, new byte[] { 1 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "WRITE of the last locked byte");
            ExpectStatus(await other.WriteAsync(stateId, 0UL, Encoding.ASCII.GetBytes("head"), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE outside the lock");
            ExpectStatus(await other.SetSizeAsync(stateId, 105UL, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "SETATTR truncating into the lock");
            ExpectStatus(await other.SetSizeAsync(stateId, 300UL, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "SETATTR extending past the lock");

            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            ExpectStatus(await other.ReadAsync(stateId, 104UL, 2U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ after grace");
            ExpectStatus(await other.WriteAsync(stateId, 109UL, new byte[] { 1 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE after grace");
            ExpectStatus(await other.SetSizeAsync(stateId, 105UL, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "SETATTR after grace");
        }

        private static async Task ReclaimableSharedLockAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-shared-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-shared-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client holder = await ConnectAsync(nodeA, "grace-shared-holder", 63, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-shared-other", 64, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome holderOpen = await holder.OpenAsync("h", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect((await holder.LockAsync("h", holderOpen.StateId!, "hl", nfs_lock_type4.READ_LT, 0UL, 8UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Holder shared LOCK should be granted.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("grace-shared-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 0UL, 8U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ under a reclaimable shared lock");
            ExpectStatus(await other.WriteAsync(otherOpen.StateId!, 2UL, new byte[] { 7 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "WRITE under a reclaimable shared lock");
        }

        private static async Task ReclaimableShareDenyAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-deny-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-deny-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client readDenier = await ConnectAsync(nodeA, "grace-deny-read", 65, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-deny-other", 66, cancellationToken).ConfigureAwait(false);
            Expect((await readDenier.OpenAsync("d", AccessBoth, DenyRead, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "The deny READ OPEN should succeed.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("grace-deny-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            ExpectStatus(await other.ReadAsync(ClusterStateV40Client.AnonymousStateId, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ against a reclaimable deny READ");
            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");

            ClusterStateNode nodeC = await CreateNodeAsync(store, "grace-deny-c", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client writeDenier = await ConnectAsync(nodeC, "grace-deny-write", 67, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome writeDeny = await writeDenier.OpenAsync("w", AccessRead, DenyWrite, cancellationToken).ConfigureAwait(false);
            Expect(writeDeny.Status == nfsstat4.NFS4_OK, "The deny WRITE OPEN should succeed, got " + writeDeny.Status + ".");
            _ = await coordinator.ReportInstanceFailedAsync("grace-deny-c", cancellationToken: cancellationToken).ConfigureAwait(false);
            ExpectStatus(await other.ReadAsync(ClusterStateV40Client.AnonymousStateId, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ against a reclaimable deny WRITE");

            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(nodeB.Server, "127.0.0.1", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            await using OpenNfsClient client = CreateV3Client(nfsPort, mountPort, "grace-deny-v3-host");
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            byte[] notes = nodeB.NotesHandle.ToArray();
            OpenNfsV3WriteResult write = await client.Files.WriteV3Async(notes, 0UL, OpenNfsWriteStability.FileSync, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            Expect(write.Status == OpenNfsV3Status.Jukebox, "NFSv3 WRITE against a reclaimable deny WRITE must get NFS3ERR_JUKEBOX, got " + write.Status + ".");
            OpenNfsV3ReadResult read = await client.Files.ReadV3Async(notes, 0UL, 4U, cancellationToken).ConfigureAwait(false);
            Expect(read.Status == OpenNfsV3Status.Ok, "NFSv3 READ against a reclaimable deny WRITE must succeed, got " + read.Status + ".");
            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            write = await client.Files.WriteV3Async(notes, 0UL, OpenNfsWriteStability.FileSync, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            Expect(write.Status == OpenNfsV3Status.Ok, "NFSv3 WRITE after grace must succeed, got " + write.Status + ".");
        }

        private static async Task ReclaimingClientAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-own-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-own-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client holder = await ConnectAsync(nodeA, "grace-own-holder", 68, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-own-other", 69, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome holderOpen = await holder.OpenAsync("h", AccessBoth, DenyRead, cancellationToken).ConfigureAwait(false);
            Expect(holderOpen.Status == nfsstat4.NFS4_OK, "Holder OPEN should succeed.");
            Expect((await holder.LockAsync("h", holderOpen.StateId!, "hl", nfs_lock_type4.WRITE_LT, 0UL, 16UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Holder LOCK should be granted.");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("grace-own-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            await holder.FailOverAsync(nodeB, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome reclaimed = await holder.ReclaimOpenAsync("h", AccessBoth, DenyRead, cancellationToken).ConfigureAwait(false);
            ExpectStatus(reclaimed.Status, nfsstat4.NFS4_OK, "Reclaim OPEN");
            ClusterStateLockOutcome reclaimedLock = await holder.LockAsync("h", reclaimed.StateId!, "hl", nfs_lock_type4.WRITE_LT, 0UL, 16UL, cancellationToken, reclaim: true).ConfigureAwait(false);
            ExpectStatus(reclaimedLock.Status, nfsstat4.NFS4_OK, "Reclaim LOCK");

            ExpectStatus(await holder.ReadAsync(reclaimed.StateId!, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "The reclaiming client's READ with its open stateid");
            ExpectStatus(await holder.WriteAsync(reclaimed.StateId!, 0UL, new byte[] { 5 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "The reclaiming client's WRITE inside its own reclaimed lock");
            ExpectStatus(await other.ReadAsync(ClusterStateV40Client.AnonymousStateId, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "Another client's READ during grace");
        }

        private static async Task ReclaimableNlmLockAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-nlm-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-nlm-b", cancellationToken, attributeMutation: true).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-nlm-other", 70, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(otherOpen.Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");
            OpenNfsNlmV4Status locked = await NlmLockAsync(nodeA, 7001U, "grace-nlm-host", 42, 0UL, 32UL, exclusive: true, reclaim: false, cancellationToken).ConfigureAwait(false);
            Expect(locked == OpenNfsNlmV4Status.Granted, "The NLM LOCK should be granted, got " + locked + ".");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("grace-nlm-a", cancellationToken: cancellationToken).ConfigureAwait(false);
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 8UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "NFSv4.0 READ inside a reclaimable NLM lock");
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 32UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "NFSv4.0 READ after a reclaimable NLM lock");

            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(nodeB.Server, "127.0.0.1", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            byte[] notes = nodeB.NotesHandle.ToArray();
            await using (OpenNfsClient stranger = CreateV3Client(nfsPort, mountPort, "grace-nlm-stranger"))
            {
                await stranger.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV3WriteResult write = await stranger.Files.WriteV3Async(notes, 4UL, OpenNfsWriteStability.FileSync, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
                Expect(write.Status == OpenNfsV3Status.Jukebox, "NFSv3 WRITE inside a reclaimable NLM lock must get NFS3ERR_JUKEBOX, got " + write.Status + ".");
                OpenNfsV3SetAttributesResult truncate = await stranger.Files.SetAttributesV3Async(notes, new OpenNfsV3SetAttributes(sizeBytes: 2UL), null, cancellationToken).ConfigureAwait(false);
                Expect(truncate.Status == OpenNfsV3Status.Jukebox, "NFSv3 SETATTR of size into a reclaimable NLM lock must get NFS3ERR_JUKEBOX, got " + truncate.Status + ".");
                OpenNfsV3WriteResult outside = await stranger.Files.WriteV3Async(notes, 40UL, OpenNfsWriteStability.FileSync, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
                Expect(outside.Status == OpenNfsV3Status.Ok, "NFSv3 WRITE outside the NLM lock must succeed, got " + outside.Status + ".");
            }

            await using (OpenNfsClient owner = CreateV3Client(nfsPort, mountPort, "grace-nlm-host"))
            {
                await owner.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV3WriteResult write = await owner.Files.WriteV3Async(notes, 4UL, OpenNfsWriteStability.FileSync, new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
                Expect(write.Status == OpenNfsV3Status.Ok, "NFSv3 WRITE from the NLM lock's own host must succeed, got " + write.Status + ".");
            }
        }

        private static async Task StoreWithoutRecordsAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            ClusterStateNode nodeA = await CreateNodeAsync(store, "grace-default-a", cancellationToken).ConfigureAwait(false);
            ClusterStateNode nodeB = await CreateNodeAsync(store, "grace-default-b", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(nodeB, "grace-default-other", 71, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(otherOpen.Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ outside grace");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync(nodeA.StateSettings.InstanceId, cancellationToken: cancellationToken).ConfigureAwait(false);
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ during grace with a store that keeps no lock ranges");
            ExpectStatus(await other.WriteAsync(otherOpen.StateId!, 0UL, new byte[] { 1 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "WRITE during grace with a store that keeps no lock ranges");
            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            ExpectStatus(await other.ReadAsync(otherOpen.StateId!, 0UL, 4U, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ after grace");
        }

        private static OpenNfsClient CreateV3Client(int nfsPort, int mountPort, string machineName)
        {
            return new OpenNfsClientBuilder()
                .WithServer("127.0.0.1", nfsPort)
                .WithMountPort(mountPort)
                .WithAuthSysCredentials(machineName, 0U, 0U)
                .Build();
        }

        private static int ReservePort()
        {
            int span = LastAssignedPort - FirstAssignedPort + 1;
            for (int attempt = 0; attempt < span; attempt++)
            {
                int port = FirstAssignedPort + (Interlocked.Increment(ref _NextPortOffset) % span);
                try
                {
                    TcpListener probe = new TcpListener(IPAddress.Loopback, port);
                    probe.Start();
                    probe.Stop();
                    return port;
                }
                catch (SocketException)
                {
                }
            }

            throw new InvalidOperationException("No free TCP port in the assigned range " + FirstAssignedPort + "-" + LastAssignedPort + ".");
        }
    }
}
