namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 delegation cases for reclaim after a restart (RFC 8881 10.2.1 and 18.16.3) and for two server instances
    /// that share one state store, where a grant on one instance is refused or recalled because of the other.
    /// </summary>
    internal static class NfsV41DelegationClusterCases
    {
        private const uint Read = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
        private const uint Both = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH;
        private const uint WantRead = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG;
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.ReclaimPrevious", "RFC 8881 10.2.1, 8.4.2.1 and 18.16.3: after a restart, OPEN with CLAIM_PREVIOUS and delegate_type OPEN_DELEGATE_READ during grace reclaims the open with a read delegation; WANT_DELEGATION with CLAIM_PREVIOUS reclaims one too; after RECLAIM_COMPLETE a reclaim is NFS4ERR_NO_GRACE", new[] { "OPEN", "WANT_DELEGATION", "RECLAIM_COMPLETE" }, ReclaimPreviousAsync, new[] { "OPEN:NFS4ERR_NO_GRACE" }),
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.ClusterRefusal", "Two instances sharing a state store: while a client of one instance holds a write delegation, the other instance grants no delegation on the file (OPEN_DELEGATE_NONE_EXT with WND4_CONTENTION) and its conflicting OPEN is NFS4ERR_DELAY until the holder, recalled through the store with CB_RECALL, returns it", new[] { "OPEN", "WANT_DELEGATION", "CB_RECALL" }, ClusterRefusalAsync, new[] { "OPEN:NFS4ERR_DELAY" }),
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.ClusterReadSharing", "Two instances sharing a state store: read delegations on both instances coexist, and a WRITE with the anonymous stateid on one instance is NFS4ERR_DELAY and recalls the other instance's read delegation through the store", new[] { "OPEN", "WRITE", "CB_RECALL" }, ClusterReadSharingAsync, new[] { "WRITE:NFS4ERR_DELAY" }),
            };
        }

        private static async Task ReclaimPreviousAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            string ownerName = "onfs-deleg41-reclaim-" + Guid.NewGuid().ToString("N");
            byte[] verifier = new byte[] { 4, 1, 4, 1, 4, 1, 4, 1 };
            byte[] openOwner = fixture.NextOwner();
            Nfs41BackchannelTestClient before = await fixture.ClientAsync(ownerName, verifier, true, cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(before, "file.txt", Read, 0U, openOwner, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "A read delegation is granted before the restart, got " + opened.Type + ".");
            byte[] otherHandle = await NfsV41DelegationFixture.HandleAsync(before, "other.txt", cancellationToken).ConfigureAwait(false);

            fixture.Wire.Services.State.SimulateRestart(TimeSpan.FromSeconds(60));

            Nfs41BackchannelTestClient after = await fixture.ClientAsync(ownerName, verifier, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res reclaimed = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(opened.Handle),
                Nfs41WireOps.OpenWith(Read, 0U, openOwner, new openflag4 { opentype = opentype4.OPEN4_NOCREATE }, new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_READ })).ConfigureAwait(false);
            Nfs41WireAssert.Compound(reclaimed, nfsstat4.NFS4_OK, "OPEN with CLAIM_PREVIOUS and OPEN_DELEGATE_READ during grace");
            open_delegation4 delegation = reclaimed.resarray![2].opopen!.resok4!.delegation!;
            Nfs41WireAssert.True(delegation.delegation_type == open_delegation_type4.OPEN_DELEGATE_READ, "The reclaim returns the read delegation (RFC 8881 10.2.1), got " + delegation.delegation_type + ".");

            COMPOUND4res wanted = await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(otherHandle), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_PREVIOUS, open_delegation_type4.OPEN_DELEGATE_READ)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(wanted, nfsstat4.NFS4_OK, "WANT_DELEGATION with CLAIM_PREVIOUS during grace");
            open_delegation_type4 wantedType = wanted.resarray![2].opwant_delegation!.wdr_resok4!.delegation_type!.Value;
            Nfs41WireAssert.True(wantedType == open_delegation_type4.OPEN_DELEGATE_READ, "WANT_DELEGATION with CLAIM_PREVIOUS reclaims a read delegation, got " + wantedType + ".");

            Nfs41WireAssert.Compound(await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
            COMPOUND4res late = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(opened.Handle),
                Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), new openflag4 { opentype = opentype4.OPEN4_NOCREATE }, new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_READ })).ConfigureAwait(false);
            Nfs41WireAssert.Final(late, nfsstat4.NFS4ERR_NO_GRACE, "CLAIM_PREVIOUS after RECLAIM_COMPLETE");
        }

        private static async Task ClusterRefusalAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationCluster cluster = NfsV41DelegationCluster.Start();
            Nfs41BackchannelTestClient holder = await cluster.ClientAsync(cluster.First, "holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await cluster.ClientAsync(cluster.Second, "other", cancellationToken).ConfigureAwait(false);

            NfsV41DelegatedOpen held = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Both, 0U, Owner("holder"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(held.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "Instance 1 grants a write delegation, got " + held.Type + ".");
            byte[] handle = await NfsV41DelegationFixture.HandleAsync(other, "file.txt", cancellationToken).ConfigureAwait(false);

            COMPOUND4res wanted = await other.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(wanted, nfsstat4.NFS4_OK, "WANT_DELEGATION on instance 2");
            open_delegation4 refused = wanted.resarray![2].opwant_delegation!.wdr_resok4!;
            Nfs41WireAssert.True(refused.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && refused.od_whynone?.ond_why == why_no_delegation4.WND4_CONTENTION, "The store refuses instance 2's grant: OPEN_DELEGATE_NONE_EXT with WND4_CONTENTION, got " + refused.delegation_type + " " + refused.od_whynone?.ond_why + ".");

            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Read, 0U, Owner("other"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "Instance 2's OPEN is NFS4ERR_DELAY while instance 1's write delegation is recalled, got " + delayed.Status + ".");
            await cluster.FirstServer.ProcessDelegationRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL on instance 1 for instance 2's OPEN", cancellationToken).ConfigureAwait(false);

            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(held.Handle), NfsV41DelegationFixture.DelegReturn(held.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN on instance 1");
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Read, 0U, Owner("other-2"), cancellationToken).ConfigureAwait(false);
            opened.ExpectOk("Instance 2's OPEN after DELEGRETURN");
        }

        private static async Task ClusterReadSharingAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationCluster cluster = NfsV41DelegationCluster.Start();
            Nfs41BackchannelTestClient first = await cluster.ClientAsync(cluster.First, "reader-1", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient second = await cluster.ClientAsync(cluster.Second, "reader-2", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen one = await NfsV41DelegationFixture.OpenAsync(first, "file.txt", Read, 0U, Owner("reader-1"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(one.Type == open_delegation_type4.OPEN_DELEGATE_READ, "Instance 1 grants a read delegation, got " + one.Type + ".");
            NfsV41DelegatedOpen two = await NfsV41DelegationFixture.OpenAsync(second, "file.txt", Read, 0U, Owner("reader-2"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(two.Type == open_delegation_type4.OPEN_DELEGATE_READ, "Instance 2 grants a read delegation alongside instance 1's, got " + two.Type + ".");
            COMPOUND4res returned = await second.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(two.Handle), NfsV41DelegationFixture.DelegReturn(two.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN on instance 2");

            COMPOUND4res written = await second.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(two.Handle), Nfs41WireOps.Write(NfsV41DelegationFixture.Anonymous(), 0UL, new byte[] { 88 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4ERR_DELAY, "WRITE on instance 2 while instance 1 holds a read delegation");
            await cluster.FirstServer.ProcessDelegationRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
            await first.WaitForAsync(() => first.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL on instance 1 for instance 2's WRITE", cancellationToken).ConfigureAwait(false);
            COMPOUND4res firstReturned = await first.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(one.Handle), NfsV41DelegationFixture.DelegReturn(one.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(firstReturned, nfsstat4.NFS4_OK, "DELEGRETURN on instance 1");
            COMPOUND4res retried = await second.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(two.Handle), Nfs41WireOps.Write(NfsV41DelegationFixture.Anonymous(), 0UL, new byte[] { 88 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(retried, nfsstat4.NFS4_OK, "WRITE on instance 2 after instance 1 returned its delegation");
        }

        private static byte[] Owner(string name)
        {
            return Encoding.ASCII.GetBytes("cluster-owner-" + name);
        }
    }
}
