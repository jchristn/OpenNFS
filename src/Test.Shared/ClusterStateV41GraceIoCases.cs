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
    /// NFSv4.1 READ, WRITE, and SETATTR of size during a grace period (RFC 8881 section 8.4.2): refused with
    /// NFS4ERR_GRACE only where state that may still be reclaimed could conflict, served otherwise. Covers the cluster
    /// grace period of a shared store and an instance's own grace period after a restart.
    /// </summary>
    internal static class ClusterStateV41GraceIoCases
    {
        private const string SuiteId = "ClusterStateSuites";
        private const string ExportSource = @"C:\exports";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("Nfs41GraceIoRefusedOnlyWhereReclaimableLockOverlaps", "RFC 8881 8.4.2: during a cluster grace period NFSv4.1 READ and WRITE get NFS4ERR_GRACE only where a reclaimable lock overlaps; the reclaiming client's own I/O is served, and RECLAIM_COMPLETE ends the refusals", ClusterGraceAsync),
                Create("Nfs41GraceIoAfterRestartTracksReclaimComplete", "RFC 8881 8.4.2: after a restart, NFSv4.1 READ, WRITE, and SETATTR of size on a file another client may still reclaim get NFS4ERR_GRACE until that client's RECLAIM_COMPLETE; files nobody may reclaim are served", RestartGraceAsync),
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

        private static stateid4 AnonymousStateId => new stateid4 { seqid = 0U, other = new byte[12] };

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
                new NfsWriteFileRequest(NotesSourcePath, 0UL, new byte[256], NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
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

        private static Task<COMPOUND4res> OpenAsync(Nfs41WireTestClient client, nfs_argop4 directory, string name, uint access, byte owner, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                directory,
                Nfs41WireOps.Open(name, access, Nfs41WireOps.ShareDenyNone, new byte[] { owner }, true, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh());
        }

        private static Task<COMPOUND4res> OpenAtRootAsync(Nfs41WireTestClient client, string name, uint access, byte owner, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),

                // The export is the root here; the second PUTROOTFH keeps OPEN and GETFH at the result indexes of the cluster case.
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, access, Nfs41WireOps.ShareDenyNone, new byte[] { owner }, true, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh());
        }

        private static Task<COMPOUND4res> ReadAsync(Nfs41WireTestClient client, byte[] handle, stateid4 stateId, ulong offset, uint count, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(stateId, offset, count));
        }

        private static Task<COMPOUND4res> WriteAsync(Nfs41WireTestClient client, byte[] handle, stateid4 stateId, ulong offset, CancellationToken cancellationToken)
        {
            return client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Write(stateId, offset, new byte[] { 7 }, stable_how4.FILE_SYNC4));
        }

        private static async Task ClusterGraceAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await using Nfs41WireTestServer node1 = await StartNodeAsync(store, "grace41-node-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer node2 = await StartNodeAsync(store, "grace41-node-2", cancellationToken).ConfigureAwait(false);
            byte[] lockOwner = Encoding.UTF8.GetBytes("grace41-lock");
            byte[] handle;
            await using (Nfs41WireTestClient before = await ConnectAsync(node1, "grace41-holder", true, cancellationToken).ConfigureAwait(false))
            {
                COMPOUND4res opened = await OpenAsync(before, Nfs41WireOps.Lookup("docs"), "notes.txt", Nfs41WireOps.ShareAccessBoth, 5, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "holder OPEN on node 1");
                handle = opened.resarray![4].opgetfh!.resok4!.@object!.Value!;
                COMPOUND4res locked = await before.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 100, 10, opened.resarray![3].opopen!.resok4!.stateid!, lockOwner)).ConfigureAwait(false);
                Nfs41WireAssert.Final(locked, nfsstat4.NFS4_OK, "holder LOCK of bytes 100-109 on node 1");
            }

            await using Nfs41WireTestClient other = await ConnectAsync(node2, "grace41-other", true, cancellationToken).ConfigureAwait(false);
            COMPOUND4res otherOpen = await OpenAsync(other, Nfs41WireOps.Lookup("docs"), "notes.txt", Nfs41WireOps.ShareAccessBoth, 6, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(otherOpen, nfsstat4.NFS4_OK, "other OPEN on node 2 before the failure");
            stateid4 otherState = otherOpen.resarray![3].opopen!.resok4!.stateid!;

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMinutes(5));
            _ = await coordinator.ReportInstanceFailedAsync("grace41-node-1", cancellationToken: cancellationToken).ConfigureAwait(false);

            Nfs41WireAssert.Final(await ReadAsync(other, handle, otherState, 104, 2, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ inside the reclaimable lock");
            Nfs41WireAssert.Final(await ReadAsync(other, handle, otherState, 0, 100, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ before the reclaimable lock");
            Nfs41WireAssert.Final(await WriteAsync(other, handle, otherState, 109, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "WRITE of the last locked byte");
            Nfs41WireAssert.Final(await WriteAsync(other, handle, otherState, 200, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE after the reclaimable lock");

            await using Nfs41WireTestClient after = await ConnectAsync(node2, "grace41-holder", false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res reclaimed = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(handle),
                Nfs41WireOps.OpenWith(
                    Nfs41WireOps.ShareAccessBoth,
                    Nfs41WireOps.ShareDenyNone,
                    new byte[] { 5 },
                    new openflag4 { opentype = opentype4.OPEN4_NOCREATE },
                    new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE })).ConfigureAwait(false);
            Nfs41WireAssert.Final(reclaimed, nfsstat4.NFS4_OK, "CLAIM_PREVIOUS on node 2");
            stateid4 reclaimedState = reclaimed.resarray![2].opopen!.resok4!.stateid!;
            Nfs41WireAssert.Final(await ReadAsync(after, handle, reclaimedState, 104, 2, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "the reclaiming client's READ inside its own lock");
            Nfs41WireAssert.Final(await ReadAsync(other, handle, otherState, 104, 2, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "another client's READ while the holder has not finished reclaiming");

            Nfs41WireAssert.Final(await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE on node 2");
            Nfs41WireAssert.Final(await ReadAsync(other, handle, otherState, 104, 2, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ after the last RECLAIM_COMPLETE");
        }

        private static async Task RestartGraceAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(90), TimeSpan.Zero, readOnly: false);
            byte[] shared;
            byte[] untouched;
            await using (Nfs41WireTestClient a = await ConnectAsync(server, "restart41-a", true, cancellationToken).ConfigureAwait(false))
            await using (Nfs41WireTestClient b = await ConnectAsync(server, "restart41-b", true, cancellationToken).ConfigureAwait(false))
            {
                COMPOUND4res openA = await OpenAtRootAsync(a, "shared.txt", Nfs41WireOps.ShareAccessBoth, 1, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(openA, nfsstat4.NFS4_OK, "client A OPEN of shared.txt");
                shared = openA.resarray![4].opgetfh!.resok4!.@object!.Value!;
                Nfs41WireAssert.Final(await WriteAsync(a, shared, openA.resarray![3].opopen!.resok4!.stateid!, 0, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "client A WRITE before restart");
                Nfs41WireAssert.Final(await OpenAtRootAsync(b, "shared.txt", Nfs41WireOps.ShareAccessRead, 2, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "client B OPEN of shared.txt");
                COMPOUND4res openU = await OpenAtRootAsync(a, "untouched.txt", Nfs41WireOps.ShareAccessBoth, 3, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(openU, nfsstat4.NFS4_OK, "client A OPEN of untouched.txt");
                untouched = openU.resarray![4].opgetfh!.resok4!.@object!.Value!;
                Nfs41WireAssert.Final(await a.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(untouched), Nfs41WireOps.Close(openU.resarray![3].opopen!.resok4!.stateid!)).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLOSE of untouched.txt");
            }

            server.Services.State.SimulateRestart(TimeSpan.FromSeconds(60));

            await using Nfs41WireTestClient afterA = await ConnectAsync(server, "restart41-a", false, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await ReadAsync(afterA, shared, AnonymousStateId, 0, 1, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ of a file client B may still reclaim");
            Nfs41WireAssert.Final(await ReadAsync(afterA, untouched, AnonymousStateId, 0, 1, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ of a file nobody may reclaim");

            COMPOUND4res reclaimed = await afterA.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(shared),
                Nfs41WireOps.OpenWith(
                    Nfs41WireOps.ShareAccessBoth,
                    Nfs41WireOps.ShareDenyNone,
                    new byte[] { 1 },
                    new openflag4 { opentype = opentype4.OPEN4_NOCREATE },
                    new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE })).ConfigureAwait(false);
            Nfs41WireAssert.Final(reclaimed, nfsstat4.NFS4_OK, "client A CLAIM_PREVIOUS of shared.txt");
            stateid4 stateA = reclaimed.resarray![2].opopen!.resok4!.stateid!;
            Nfs41WireAssert.Final(await WriteAsync(afterA, shared, stateA, 0, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "client A WRITE while client B may still reclaim");
            Nfs41WireAssert.Final(await afterA.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(shared), Nfs41WireOps.SetAttr(stateA, Nfs41WireOps.SizeAttribute(0))).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "client A SETATTR of size while client B may still reclaim");

            await using Nfs41WireTestClient afterB = await ConnectAsync(server, "restart41-b", false, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await afterB.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "client B RECLAIM_COMPLETE without reclaiming");
            Nfs41WireAssert.Final(await ReadAsync(afterA, shared, stateA, 0, 1, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "client A READ once only its own records remain");
            Nfs41WireAssert.Final(await WriteAsync(afterA, shared, stateA, 0, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "client A WRITE once only its own records remain");
            Nfs41WireAssert.Final(await afterA.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(shared), Nfs41WireOps.SetAttr(stateA, Nfs41WireOps.SizeAttribute(0))).ConfigureAwait(false), nfsstat4.NFS4_OK, "client A SETATTR of size once only its own records remain");
        }
    }
}
