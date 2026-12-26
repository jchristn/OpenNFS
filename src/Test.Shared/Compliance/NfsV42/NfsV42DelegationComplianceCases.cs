namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 file delegations (RFC 7862 Section 13, FDELG feature, with RFC 8881 Sections 10.2 to 10.4 and 20) on the
    /// NFSv4.2 listener: the CB_NULL probe, CB_COMPOUND with CB_SEQUENCE and minor version 2, CB_RECALL, CB_GETATTR, and
    /// CB_RECALL_ANY.
    /// </summary>
    internal static class NfsV42DelegationComplianceCases
    {
        private const uint Read = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
        private const uint Both = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH;
        private const uint WantRead = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG;
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Adds the cases.
        /// </summary>
        /// <param name="cases">The list to add to.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Server(ComplianceProtocol.NfsV42, "Deleg.RecallAndGetattr", "RFC 7862 13 and RFC 8881 10.2, 10.4.3, 10.4.4, 20.1, 20.2 and 20.9: on the NFSv4.2 listener the server probes the backchannel with CB_NULL before granting, answers GETATTR of a write-delegated file through CB_GETATTR, and recalls with CB_COMPOUND { CB_SEQUENCE, CB_RECALL } carrying minor version 2", new[] { "CB_NULL", "CB_COMPOUND", "CB_SEQUENCE", "CB_RECALL", "CB_GETATTR", "OPEN", "DELEGRETURN" }, RecallAndGetattrAsync, new[] { "OPEN:NFS4ERR_DELAY" }));
            cases.Add(ComplianceCases.Server(ComplianceProtocol.NfsV42, "Deleg.RecallAny", "RFC 8881 20.6 on the NFSv4.2 listener: at the per-client limit an OPEN gets OPEN_DELEGATE_NONE_EXT with WND4_RESOURCE and the server sends CB_RECALL_ANY", new[] { "CB_RECALL_ANY", "OPEN" }, RecallAnyAsync, null));
        }

        private static async Task RecallAndGetattrAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("v42-getattr-holder", cancellationToken, minorVersion: 2U).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("v42-getattr-other", cancellationToken, minorVersion: 2U).ConfigureAwait(false);
            Nfs41WireAssert.True(holder.NullCount > 0, "The server probed the NFSv4.2 backchannel with CB_NULL.");
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Both, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "An NFSv4.2 OPEN for write gets a write delegation, got " + opened.Type + ".");

            holder.SetAttributes(opened.Handle, 1UL, 2468UL);
            Dictionary<uint, ulong> modified = await GetSizeAndChangeAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_GETATTR).Count > 0, "GETATTR of change and size asks the holder with CB_GETATTR.");
            Nfs41WireAssert.True(modified[4U] == 2468UL, "A modified answer reports the holder's size, got " + modified[4U] + ".");
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_GETATTR)[0].MinorVersion == 2U, "CB_COMPOUND carries minor version 2.");

            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "The conflicting NFSv4.2 OPEN is NFS4ERR_DELAY, got " + delayed.Status + ".");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL)[0].MinorVersion == 2U, "The recall's CB_COMPOUND carries minor version 2.");
            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(opened.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN");
            NfsV41DelegatedOpen after = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            after.ExpectOk("The NFSv4.2 OPEN after DELEGRETURN");
        }

        private static async Task RecallAnyAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start(new NfsDelegationSettings { Enabled = true, MaximumDelegationsPerClient = 1 });
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("v42-recallany", cancellationToken, minorVersion: 2U).ConfigureAwait(false);
            NfsV41DelegatedOpen first = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.Type == open_delegation_type4.OPEN_DELEGATE_READ, "The first delegation is granted, got " + first.Type + ".");
            NfsV41DelegatedOpen second = await NfsV41DelegationFixture.OpenAsync(client, "other.txt", Read | WantRead, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            second.ExpectOk("OPEN past the limit");
            Nfs41WireAssert.True(second.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && second.WhyNone == why_no_delegation4.WND4_RESOURCE, "Past the limit the OPEN is NONE_EXT with WND4_RESOURCE, got " + second.Type + "/" + second.WhyNone + ".");
            await client.WaitForAsync(() => client.CallsOf(nfs_cb_opnum4.OP_CB_RECALL_ANY).Count > 0, _Wait, "CB_RECALL_ANY", cancellationToken).ConfigureAwait(false);
        }

        private static async Task<Dictionary<uint, ulong>> GetSizeAndChangeAsync(Nfs41BackchannelTestClient client, byte[] handle, CancellationToken cancellationToken)
        {
            // RFC 8881 10.4.3 allows NFS4ERR_DELAY while the CB_GETATTR answer is outstanding.
            for (int attempt = 0; attempt < 50; attempt++)
            {
                COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetAttr((1U << 3) | (1U << 4))).ConfigureAwait(false);
                if (result.status == nfsstat4.NFS4_OK)
                {
                    return NfsV41ComplianceChecks.Decode(result.resarray![2].opgetattr!.resok4!.obj_attributes!);
                }

                Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_DELAY, "GETATTR while a write delegation is held");
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }

            throw new TimeoutException("GETATTR stayed NFS4ERR_DELAY.");
        }
    }
}
