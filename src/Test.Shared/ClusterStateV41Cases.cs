namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// NFSv4.1 cases with two server instances in one process sharing an <see cref="InMemoryNfsStateStore"/>
    /// (docs/clustering.md). Each instance has its own file system object and host lock manager, so conflicts between
    /// instances can only be detected through the store.
    /// </summary>
    internal static class ClusterStateV41Cases
    {
        private const string SuiteId = "ClusterStateSuites";
        private const string ExportSource = @"C:\exports";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("Nfs41ShareDenyAcrossInstances", "RFC 8881 9.7: an NFSv4.1 OPEN share deny held through one instance refuses a conflicting OPEN on another instance", ShareDenyAcrossInstancesAsync),
                Create("Nfs41ByteRangeLockAcrossInstances", "RFC 8881 18.10, 18.11: an NFSv4.1 LOCK held through one instance refuses a conflicting LOCK and LOCKT on another instance", ByteRangeLockAcrossInstancesAsync),
                Create("Nfs41StoreRecordsClient", "The state store records each confirmed NFSv4.1 client with its identity, owning instance, protocol and lease expiry", StoreRecordsClientAsync),
                Create("Nfs41LeaseExpiryReleasesClusterState", "RFC 8881 8.3: share reservations of an NFSv4.1 client whose store lease ended no longer block other instances", LeaseExpiryReleasesClusterStateAsync),
                Create("Nfs41InstanceFailureGraceAndReclaim", "RFC 8881 8.4.2, 8.4.3, 18.51: after an instance failure the cluster is in grace; non-reclaim OPEN, LOCK and LOCKT get NFS4ERR_GRACE, the client reclaims its open and lock on the surviving instance, and its RECLAIM_COMPLETE ends the grace period", InstanceFailureGraceAndReclaimAsync),
                Create("Nfs41BadReclaimsRejected", "RFC 8881 8.4.3: NFSv4.1 reclaims of state the client did not hold are NFS4ERR_RECLAIM_BAD; after RECLAIM_COMPLETE or outside grace they are NFS4ERR_NO_GRACE", BadReclaimsRejectedAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }

        private static async Task<Nfs41WireTestServer> StartNodeAsync(INfsStateStore store, string instanceId, CancellationToken cancellationToken)
        {
            CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [ExportSource] = NfsPathKind.Directory,
                    [@"C:\exports\docs"] = NfsPathKind.Directory,
                    [NotesSourcePath] = NfsPathKind.File,
                });
            await fileSystem.WriteFileAsync(
                new NfsWriteFileRequest(NotesSourcePath, 0UL, Encoding.UTF8.GetBytes("cluster-state"), NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
            NfsStateSettings settings = new NfsStateSettings
            {
                Store = store,
                InstanceId = instanceId,
            };
            return Nfs41WireTestServer.Start(fileSystem, ExportSource, settings, TimeSpan.FromSeconds(90));
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer node, string owner, bool reclaimComplete, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(node.Port, cancellationToken).ConfigureAwait(false);
            if (reclaimComplete)
            {
                await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await client.EstablishWithoutReclaimCompleteAsync(owner, cancellationToken).ConfigureAwait(false);
            }

            return client;
        }

        private static Task<COMPOUND4res> OpenNotesAsync(Nfs41WireTestClient client, uint access, uint deny, byte owner, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("docs"),
                Nfs41WireOps.Open("notes.txt", access, deny, new byte[] { owner }, false, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh());
        }

        private static stateid4 OpenStateId(COMPOUND4res result)
        {
            return result.resarray![3].opopen!.resok4!.stateid!;
        }

        private static byte[] OpenHandle(COMPOUND4res result)
        {
            return result.resarray![4].opgetfh!.resok4!.@object!.Value!;
        }

        private static Task<COMPOUND4res> ReclaimOpenAsync(Nfs41WireTestClient client, byte[] handle, uint access, uint deny, byte owner, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(handle),
                Nfs41WireOps.OpenWith(
                    access,
                    deny,
                    new byte[] { owner },
                    new openflag4 { opentype = opentype4.OPEN4_NOCREATE },
                    new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE }));
        }

        private static nfs_argop4 ReclaimLock(nfs_lock_type4 type, ulong offset, ulong length, stateid4 openStateId, byte[] lockOwner)
        {
            nfs_argop4 operation = Nfs41WireOps.LockNewOwner(type, offset, length, openStateId, lockOwner);
            operation.oplock!.reclaim = true;
            return operation;
        }

        private static async Task ShareDenyAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientA = await ConnectAsync(node1, "cluster41-share-a", true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientB = await ConnectAsync(node2, "cluster41-share-b", true, cancellationToken).ConfigureAwait(false);

            COMPOUND4res openA = await OpenNotesAsync(clientA, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite, 1, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(openA, nfsstat4.NFS4_OK, "client A OPEN read deny write on node 1");

            COMPOUND4res writeB = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(writeB, 3, nfsstat4.NFS4ERR_SHARE_DENIED, "client B OPEN for write on node 2");

            COMPOUND4res denyReadB = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyRead, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(denyReadB, 3, nfsstat4.NFS4ERR_SHARE_DENIED, "client B OPEN denying read on node 2");

            COMPOUND4res readB = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(readB, nfsstat4.NFS4_OK, "client B compatible OPEN for read on node 2");

            COMPOUND4res upgradeB = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(upgradeB, 3, nfsstat4.NFS4ERR_SHARE_DENIED, "client B upgrading its open to write on node 2");
            COMPOUND4res readStillB = await clientB.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(readB)), Nfs41WireOps.Read(OpenStateId(readB), 0, 5)).ConfigureAwait(false);
            Nfs41WireAssert.Final(readStillB, nfsstat4.NFS4_OK, "READ with client B's open after the refused upgrade");

            COMPOUND4res closeA = await clientA.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(openA)), Nfs41WireOps.Close(OpenStateId(openA))).ConfigureAwait(false);
            Nfs41WireAssert.Final(closeA, nfsstat4.NFS4_OK, "client A CLOSE on node 1");

            COMPOUND4res writeAfterClose = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 3, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(writeAfterClose, nfsstat4.NFS4_OK, "client B OPEN for write after node 1's CLOSE");
        }

        private static async Task ByteRangeLockAcrossInstancesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientA = await ConnectAsync(node1, "cluster41-lock-a", true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientB = await ConnectAsync(node2, "cluster41-lock-b", true, cancellationToken).ConfigureAwait(false);

            COMPOUND4res openA = await OpenNotesAsync(clientA, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, cancellationToken).ConfigureAwait(false);
            COMPOUND4res openB = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(openA, nfsstat4.NFS4_OK, "client A OPEN");
            Nfs41WireAssert.Final(openB, nfsstat4.NFS4_OK, "client B OPEN");

            COMPOUND4res lockA = await clientA.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(openA)), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 100, OpenStateId(openA), Encoding.UTF8.GetBytes("a-lock"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(lockA, nfsstat4.NFS4_OK, "client A write LOCK on node 1");

            COMPOUND4res lockB = await clientB.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(openB)), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 50, 10, OpenStateId(openB), Encoding.UTF8.GetBytes("b-lock"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(lockB, nfsstat4.NFS4ERR_DENIED, "client B overlapping write LOCK on node 2");

            COMPOUND4res testB = await clientB.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(openB)), Nfs41WireOps.LockTest(nfs_lock_type4.READ_LT, 10, 1, clientB.ClientId, Encoding.UTF8.GetBytes("b-lock"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(testB, nfsstat4.NFS4ERR_DENIED, "client B LOCKT on node 2");

            COMPOUND4res disjointB = await clientB.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(openB)), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 100, 10, OpenStateId(openB), Encoding.UTF8.GetBytes("b-lock"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(disjointB, nfsstat4.NFS4_OK, "client B disjoint LOCK on node 2");
        }

        private static async Task StoreRecordsClientAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(node1, "cluster41-record", true, cancellationToken).ConfigureAwait(false);

            string identity = "nfs4.1:" + Convert.ToHexString(Encoding.UTF8.GetBytes("cluster41-record"));
            IReadOnlyList<NfsStateClient> records = await store.FindClientsAsync(identity, cancellationToken).ConfigureAwait(false);
            Expect(records.Count == 1, "The store must hold one record for the confirmed NFSv4.1 client, found " + records.Count + ".");
            NfsStateClient record = records[0];
            Expect(record.InstanceId == "node-1", "The client record must name node-1, got " + record.InstanceId + ".");
            Expect(record.Protocol == "nfs4.1", "The client record's protocol must be nfs4.1, got " + record.Protocol + ".");
            Expect(record.ExpiresUtc.HasValue && record.ExpiresUtc.Value > node1.Clock.UtcNow(), "The client record must carry a lease expiry in the future.");

            COMPOUND4res destroyed = await client.SendAsync(new[] { Nfs41WireOps.DestroySession(client.SessionId) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(destroyed, nfsstat4.NFS4_OK, "DESTROY_SESSION");
            COMPOUND4res destroyedClient = await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(destroyedClient, nfsstat4.NFS4_OK, "DESTROY_CLIENTID");
            IReadOnlyList<NfsStateClient> afterDestroy = await store.FindClientsAsync(identity, cancellationToken).ConfigureAwait(false);
            Expect(afterDestroy.Count == 0, "DESTROY_CLIENTID must remove the client record from the store.");
        }

        private static async Task LeaseExpiryReleasesClusterStateAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientA = await ConnectAsync(node1, "cluster41-expiry-a", true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient clientB = await ConnectAsync(node2, "cluster41-expiry-b", true, cancellationToken).ConfigureAwait(false);

            COMPOUND4res openA = await OpenNotesAsync(clientA, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite, 1, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(openA, nfsstat4.NFS4_OK, "client A OPEN deny write on node 1");
            COMPOUND4res refused = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(refused, 3, nfsstat4.NFS4ERR_SHARE_DENIED, "client B OPEN for write while client A's lease runs");

            // Client A stops renewing (node 1 is silent); on node 2's clock its store lease has ended.
            node2.Clock.Advance(TimeSpan.FromSeconds(200));
            COMPOUND4res allowed = await OpenNotesAsync(clientB, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 2, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(allowed, nfsstat4.NFS4_OK, "client B OPEN for write after client A's store lease ended");
        }

        private static async Task InstanceFailureGraceAndReclaimAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            byte[] lockOwner = Encoding.UTF8.GetBytes("reclaim-lock");
            byte[] handle;
            await using (Nfs41WireTestClient before = await ConnectAsync(node1, "cluster41-reclaim", true, cancellationToken).ConfigureAwait(false))
            {
                COMPOUND4res opened = await OpenNotesAsync(before, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyWrite, 7, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN on node 1 before the failure");
                handle = OpenHandle(opened);
                COMPOUND4res locked = await before.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, OpenStateId(opened), lockOwner)).ConfigureAwait(false);
                Nfs41WireAssert.Final(locked, nfsstat4.NFS4_OK, "LOCK on node 1 before the failure");
            }

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMinutes(5));
            await coordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);

            await using Nfs41WireTestClient other = await ConnectAsync(node2, "cluster41-other", true, cancellationToken).ConfigureAwait(false);
            COMPOUND4res graceOpen = await OpenNotesAsync(other, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(graceOpen, 3, nfsstat4.NFS4ERR_GRACE, "non-reclaim OPEN on node 2 during the cluster grace period");
            COMPOUND4res graceTest = await other.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockTest(nfs_lock_type4.READ_LT, 0, 1, other.ClientId, new byte[] { 1 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(graceTest, nfsstat4.NFS4ERR_GRACE, "LOCKT on node 2 during the cluster grace period");

            // The client of the failed instance comes back through the load balancer to node 2 with the same co_ownerid.
            await using Nfs41WireTestClient after = await ConnectAsync(node2, "cluster41-reclaim", false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res reclaimed = await ReclaimOpenAsync(after, handle, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyWrite, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(reclaimed, nfsstat4.NFS4_OK, "CLAIM_PREVIOUS of the open held on node 1");
            stateid4 reclaimedOpen = reclaimed.resarray![2].opopen!.resok4!.stateid!;
            COMPOUND4res reclaimedLock = await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), ReclaimLock(nfs_lock_type4.WRITE_LT, 0, 10, reclaimedOpen, lockOwner)).ConfigureAwait(false);
            Nfs41WireAssert.Final(reclaimedLock, nfsstat4.NFS4_OK, "LOCK reclaim of the lock held on node 1");

            COMPOUND4res complete = await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(complete, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE on node 2");
            NfsGracePeriod? grace = await store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            Expect(grace is null || !grace.IsActive(DateTimeOffset.UtcNow), "The last reclaiming client's RECLAIM_COMPLETE must end the cluster grace period (RFC 8881 8.4.2).");

            COMPOUND4res writeOther = await OpenNotesAsync(other, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 1, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(writeOther, 3, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN for write after grace against the reclaimed deny write");
            COMPOUND4res readOther = await OpenNotesAsync(other, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(readOther, nfsstat4.NFS4_OK, "compatible OPEN for read after grace");
            COMPOUND4res lockOther = await other.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.READ_LT, 5, 1, OpenStateId(readOther), new byte[] { 2 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(lockOther, nfsstat4.NFS4ERR_DENIED, "LOCK overlapping the reclaimed lock");
        }

        private static async Task BadReclaimsRejectedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            byte[] handle;
            await using (Nfs41WireTestClient before = await ConnectAsync(node1, "cluster41-bad", true, cancellationToken).ConfigureAwait(false))
            {
                COMPOUND4res opened = await OpenNotesAsync(before, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 7, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN on node 1 before the failure");
                handle = OpenHandle(opened);
            }

            await using Nfs41WireTestClient outside = await ConnectAsync(node2, "cluster41-outside", false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res noGrace = await ReclaimOpenAsync(outside, handle, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(noGrace, nfsstat4.NFS4ERR_NO_GRACE, "CLAIM_PREVIOUS outside a grace period");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMinutes(5));
            await coordinator.ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);

            await using Nfs41WireTestClient after = await ConnectAsync(node2, "cluster41-bad", false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res wrongAccess = await ReclaimOpenAsync(after, handle, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(wrongAccess, nfsstat4.NFS4ERR_RECLAIM_BAD, "CLAIM_PREVIOUS with access the client never held");
            COMPOUND4res wrongOwner = await ReclaimOpenAsync(after, handle, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 8, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(wrongOwner, nfsstat4.NFS4ERR_RECLAIM_BAD, "CLAIM_PREVIOUS by an open owner that held nothing");

            await using Nfs41WireTestClient stranger = await ConnectAsync(node2, "cluster41-stranger", false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res strangerReclaim = await ReclaimOpenAsync(stranger, handle, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(strangerReclaim, nfsstat4.NFS4ERR_RECLAIM_BAD, "CLAIM_PREVIOUS by a client that held no state");

            COMPOUND4res complete = await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(complete, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
            COMPOUND4res afterComplete = await ReclaimOpenAsync(after, handle, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(afterComplete, nfsstat4.NFS4ERR_NO_GRACE, "CLAIM_PREVIOUS after the client's RECLAIM_COMPLETE");
        }
    }
}
