namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 delegation compliance cases (RFC 8881 Sections 10.2 to 10.4, 18.6, 18.16, 18.46, 18.49, 20.2, 20.6, and
    /// 20.9) against a server with delegations enabled and clients whose connection is their backchannel.
    /// </summary>
    internal static class NfsV41DelegationComplianceCases
    {
        private const uint Read = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
        private const uint Write = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE;
        private const uint Both = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH;
        private const uint WantRead = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG;
        private const uint WantWrite = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG;
        private const uint WantAny = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_ANY_DELEG;
        private const uint WantNone = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_NO_DELEG;
        private const uint WantCancel = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_CANCEL;
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Deleg.ReadGrantAndReturn", "RFC 8881 10.2, 10.4, 18.16.3 and 18.6.3: once the backchannel answered CB_NULL, OPEN for read grants OPEN_DELEGATE_READ with its own stateid; the delegation survives CLOSE, its stateid reads, WRITE with it is NFS4ERR_OPENMODE, DELEGRETURN ends it, and a second DELEGRETURN is NFS4ERR_BAD_STATEID", new[] { "OPEN", "DELEGRETURN", "CB_NULL" }, new[] { "DELEGRETURN:NFS4ERR_BAD_STATEID" }, ReadGrantAndReturnAsync),
                Case("Deleg.NoBackchannel", "RFC 8881 10.2 and 18.16.3: a client with no backchannel gets no delegation, and an OPEN with a want gets OPEN_DELEGATE_NONE_EXT with a reason", new[] { "OPEN" }, null, NoBackchannelAsync),
                Case("Deleg.Wants", "RFC 8881 18.16.3: WANT_NO_DELEG is OPEN_DELEGATE_NONE_EXT with WND4_NOT_WANTED, WANT_CANCEL WND4_CANCELLED, WANT_WRITE_DELEG on a read open grants OPEN_DELEGATE_WRITE, WANT_ANY on a write open OPEN_DELEGATE_WRITE, and asking for a write delegation while holding a read one WND4_NOT_SUPP_UPGRADE", new[] { "OPEN" }, null, WantsAsync),
                Case("Deleg.RecallOnOpen", "RFC 8881 10.4.4, 18.16.4, 20.2 and 20.9: another client's conflicting OPEN is NFS4ERR_DELAY while the server sends CB_COMPOUND { CB_SEQUENCE, CB_RECALL } with the delegation stateid and filehandle on the holder's backchannel; after DELEGRETURN the OPEN succeeds", new[] { "OPEN", "DELEGRETURN", "CB_COMPOUND", "CB_RECALL", "CB_SEQUENCE" }, new[] { "OPEN:NFS4ERR_DELAY" }, RecallOnOpenAsync),
                Case("Deleg.RecallOnOperations", "RFC 8881 10.4.4 and 10.2: another client's WRITE, SETATTR, REMOVE, RENAME and LINK of a delegated file is NFS4ERR_DELAY and recalls the delegation; READ conflicts with a write delegation only", new[] { "WRITE", "SETATTR", "REMOVE", "RENAME", "LINK", "READ" }, new[] { "WRITE:NFS4ERR_DELAY", "SETATTR:NFS4ERR_DELAY", "REMOVE:NFS4ERR_DELAY", "RENAME:NFS4ERR_DELAY", "LINK:NFS4ERR_DELAY", "READ:NFS4ERR_DELAY" }, RecallOnOperationsAsync),
                Case("Deleg.CbGetattr", "RFC 8881 10.4.3 and 20.1: GETATTR of size or change by another client while a write delegation is held asks the holder with CB_GETATTR; an unmodified answer leaves the server's values, a modified one reports the holder's size and a change greater than any before", new[] { "GETATTR", "CB_GETATTR" }, null, CbGetattrAsync),
                Case("Deleg.Revocation", "RFC 8881 10.2.1, 10.4.6 (lease) and 18.46.3: a recalled delegation is not revoked before a lease period has passed; then its stateid is NFS4ERR_DELEG_REVOKED for READ, DELEGRETURN and TEST_STATEID, SEQUENCE reports SEQ4_STATUS_RECALLABLE_STATE_REVOKED until FREE_STATEID, and the conflicting OPEN proceeds", new[] { "DELEGRETURN", "SEQUENCE", "FREE_STATEID", "TEST_STATEID" }, new[] { "DELEGRETURN:NFS4ERR_DELEG_REVOKED" }, RevocationAsync),
                Case("Deleg.CbPathDown", "RFC 8881 18.46.3 and 2.10.3.1: when a callback on the backchannel gets no reply, SEQUENCE reports SEQ4_STATUS_CB_PATH_DOWN_SESSION and SEQ4_STATUS_CB_PATH_DOWN, and no new delegation is granted", new[] { "SEQUENCE" }, null, CbPathDownAsync),
                Case("Deleg.WantDelegation", "RFC 8881 18.49.3: WANT_DELEGATION with no want is NFS4ERR_INVAL, WANT_READ_DELEG on a file grants OPEN_DELEGATE_READ without an open, a directory is OPEN_DELEGATE_NONE_EXT with WND4_IS_DIR, never OPEN_DELEGATE_NONE, and CLAIM_DELEG_PREV_FH is NFS4ERR_NOTSUPP", new[] { "WANT_DELEGATION" }, new[] { "WANT_DELEGATION:NFS4ERR_INVAL", "WANT_DELEGATION:NFS4ERR_NOTSUPP" }, WantDelegationAsync),
                Case("Deleg.ClaimDelegateCur", "RFC 8881 18.16.3 and 10.2.1: OPEN with CLAIM_DELEG_CUR_FH or CLAIM_DELEGATE_CUR and the delegation stateid opens the file without a new delegation; an open stateid is NFS4ERR_BAD_STATEID; CLAIM_DELEGATE_PREV and CLAIM_DELEG_PREV_FH are NFS4ERR_NOTSUPP", new[] { "OPEN" }, new[] { "OPEN:NFS4ERR_BAD_STATEID", "OPEN:NFS4ERR_NOTSUPP" }, ClaimDelegateCurAsync),
                Case("Deleg.RecallAny", "RFC 8881 20.6 and 18.16.3: at the per-client limit an OPEN gets OPEN_DELEGATE_NONE_EXT with WND4_RESOURCE and the server sends CB_RECALL_ANY for read and write delegations", new[] { "OPEN", "CB_RECALL_ANY" }, null, RecallAnyAsync),
                Case("Deleg.ExternalRecall", "OpenNfsServer.RecallDelegationsAsync recalls the delegations on a file with CB_RECALL and reports them outstanding until DELEGRETURN", new[] { "CB_RECALL" }, null, ExternalRecallAsync),
                Case("Deleg.MinorVersion2", "RFC 7862 and RFC 8881 20.9: an NFSv4.2 session gets delegations too, and its CB_COMPOUND carries minor version 2", new[] { "OPEN", "CB_RECALL" }, null, MinorVersion2Async),
                Case("Deleg.OffByDefault", "Delegations are off by default: OPEN grants none, a want gets OPEN_DELEGATE_NONE_EXT, and WANT_DELEGATION is NFS4ERR_NOTSUPP (RFC 8881 Section 17)", new[] { "OPEN", "WANT_DELEGATION" }, new[] { "WANT_DELEGATION:NFS4ERR_NOTSUPP" }, OffByDefaultAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string[] entries, string[]? errors, Func<CancellationToken, Task> body)
        {
            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, entries, body, errors);
        }

        private static async Task ReadGrantAndReturnAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("a", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            opened.ExpectOk("OPEN");
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "OPEN for read grants OPEN_DELEGATE_READ, got " + opened.Type + ".");
            stateid4 delegation = opened.DelegationStateId!;
            Nfs41WireAssert.True(delegation.seqid == 1U && !delegation.other!.SequenceEqual(opened.StateId.other!), "The delegation stateid has seqid 1 and differs from the open stateid.");
            Nfs41WireAssert.True(opened.Delegation.read!.permissions?.access_mask?.Value == 0U, "The permissions ACE grants nothing, so the client checks access with ACCESS.");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Close(opened.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(closed, nfsstat4.NFS4_OK, "CLOSE");
            COMPOUND4res read = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Read(delegation, 0UL, 64U)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(read, nfsstat4.NFS4_OK, "READ with the delegation stateid after CLOSE (the delegation belongs to the client, RFC 8881 10.2)");
            COMPOUND4res written = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Write(delegation, 0UL, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4ERR_OPENMODE, "WRITE with a read delegation stateid");
            COMPOUND4res returned = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(delegation)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN");
            COMPOUND4res again = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(delegation)).ConfigureAwait(false);
            Nfs41WireAssert.Final(again, nfsstat4.NFS4ERR_BAD_STATEID, "A second DELEGRETURN");
        }

        private static async Task NoBackchannelAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("nobc", cancellationToken, backchannel: false).ConfigureAwait(false);
            await fixture.RunPassAsync(cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen plain = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            plain.ExpectOk("OPEN");
            Nfs41WireAssert.True(plain.Type == open_delegation_type4.OPEN_DELEGATE_NONE, "Without a backchannel no delegation is granted (RFC 8881 10.2), got " + plain.Type + ".");
            NfsV41DelegatedOpen wanted = await NfsV41DelegationFixture.OpenAsync(client, "other.txt", Read | WantRead, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            wanted.ExpectOk("OPEN with WANT_READ_DELEG");
            Nfs41WireAssert.True(wanted.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && wanted.WhyNone.HasValue, "A want that is not met is OPEN_DELEGATE_NONE_EXT with a reason, got " + wanted.Type + ".");
        }

        private static async Task WantsAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("wants", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen none = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read | WantNone, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            none.ExpectOk("OPEN with WANT_NO_DELEG");
            Nfs41WireAssert.True(none.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && none.WhyNone == why_no_delegation4.WND4_NOT_WANTED, "WANT_NO_DELEG is NONE_EXT with WND4_NOT_WANTED, got " + none.Type + "/" + none.WhyNone + ".");
            NfsV41DelegatedOpen cancel = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read | WantCancel, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            cancel.ExpectOk("OPEN with WANT_CANCEL");
            Nfs41WireAssert.True(cancel.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && cancel.WhyNone == why_no_delegation4.WND4_CANCELLED, "WANT_CANCEL is NONE_EXT with WND4_CANCELLED, got " + cancel.Type + "/" + cancel.WhyNone + ".");

            NfsV41DelegatedOpen write = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read | WantWrite, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            write.ExpectOk("OPEN for read with WANT_WRITE_DELEG");
            Nfs41WireAssert.True(write.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "WANT_WRITE_DELEG grants a write delegation whatever the share access, got " + write.Type + ".");
            Nfs41WireAssert.True(write.Delegation.write!.space_limit?.limitby == limit_by4.NFS_LIMIT_SIZE, "A write delegation carries a space limit.");

            NfsV41DelegatedOpen any = await NfsV41DelegationFixture.OpenAsync(client, "other.txt", Both | WantAny, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            any.ExpectOk("OPEN for write with WANT_ANY_DELEG");
            Nfs41WireAssert.True(any.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "WANT_ANY_DELEG on a write open grants a write delegation, got " + any.Type + ".");

            Nfs41BackchannelTestClient second = await fixture.ClientAsync("wants-upgrade", cancellationToken).ConfigureAwait(false);
            File.WriteAllText(System.IO.Path.Combine(fixture.Root, "third.txt"), "third");
            NfsV41DelegatedOpen readDelegation = await NfsV41DelegationFixture.OpenAsync(second, "third.txt", Read | WantRead, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(readDelegation.Type == open_delegation_type4.OPEN_DELEGATE_READ, "WANT_READ_DELEG grants a read delegation, got " + readDelegation.Type + ".");
            NfsV41DelegatedOpen upgrade = await NfsV41DelegationFixture.OpenAsync(second, "third.txt", Read | WantWrite, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            upgrade.ExpectOk("OPEN asking for an upgrade");
            Nfs41WireAssert.True(upgrade.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && upgrade.WhyNone == why_no_delegation4.WND4_NOT_SUPP_UPGRADE, "An upgrade the server does not support is NONE_EXT with WND4_NOT_SUPP_UPGRADE, got " + upgrade.Type + "/" + upgrade.WhyNone + ".");
        }

        private static async Task RecallOnOpenAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("other", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "The holder gets a read delegation, got " + opened.Type + ".");
            byte[] otherOwner = fixture.NextOwner();
            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, otherOwner, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "A conflicting OPEN is NFS4ERR_DELAY while the recall is outstanding, got " + delayed.Status + ".");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestCall recall = holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL)[0];
            Nfs41WireAssert.True(recall.StateId?.other is byte[] recalled && recalled.SequenceEqual(opened.DelegationStateId!.other!), "CB_RECALL names the delegation stateid.");
            Nfs41WireAssert.True(recall.FileHandle == Convert.ToHexString(opened.Handle), "CB_RECALL names the delegated file's filehandle.");
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_SEQUENCE).Count > 0 && holder.LastCallbackSequence >= 1U, "CB_COMPOUND starts with CB_SEQUENCE (RFC 8881 20.9.3).");
            NfsV41DelegatedOpen stillDelayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, otherOwner, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(stillDelayed.Status == nfsstat4.NFS4ERR_DELAY, "The OPEN stays delayed until the delegation is returned, got " + stillDelayed.Status + ".");
            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(opened.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN after CB_RECALL");
            NfsV41DelegatedOpen retried = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, otherOwner, cancellationToken).ConfigureAwait(false);
            retried.ExpectOk("The OPEN after DELEGRETURN");
        }

        private static async Task RecallOnOperationsAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("ops-holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("ops-other", cancellationToken).ConfigureAwait(false);
            byte[] directory = await NfsV41DelegationFixture.HandleAsync(other, string.Empty, cancellationToken).ConfigureAwait(false);

            // Read delegation: READ by another client does not conflict; WRITE does.
            NfsV41DelegatedOpen readDelegation = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(readDelegation.Type == open_delegation_type4.OPEN_DELEGATE_READ, "A read delegation is granted, got " + readDelegation.Type + ".");
            COMPOUND4res read = await other.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(readDelegation.Handle), Nfs41WireOps.Read(NfsV41DelegationFixture.Anonymous(), 0UL, 16U)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(read, nfsstat4.NFS4_OK, "READ by another client under a read delegation");
            await ExpectDelayAndReturnAsync(fixture, holder, other, readDelegation, "WRITE", Nfs41WireOps.PutFh(readDelegation.Handle), Nfs41WireOps.Write(NfsV41DelegationFixture.Anonymous(), 0UL, new byte[] { 65 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);

            // SETATTR of the size.
            NfsV41DelegatedOpen forSetattr = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(forSetattr.Type == open_delegation_type4.OPEN_DELEGATE_READ, "A read delegation is granted again, got " + forSetattr.Type + ".");
            fattr4 size = new fattr4
            {
                attrmask = new bitmap4 { Value = new[] { 1U << 4 } },
                attr_vals = new attrlist4 { Value = new byte[] { 0, 0, 0, 0, 0, 0, 0, 4 } },
            };
            await ExpectDelayAndReturnAsync(fixture, holder, other, forSetattr, "SETATTR", Nfs41WireOps.PutFh(forSetattr.Handle), Nfs41WireOps.SetAttr(NfsV41DelegationFixture.Anonymous(), size)).ConfigureAwait(false);

            // REMOVE, RENAME, LINK of the delegated file.
            NfsV41DelegatedOpen forRemove = await NfsV41DelegationFixture.OpenAsync(holder, "other.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            await ExpectDelayAndReturnAsync(fixture, holder, other, forRemove, "REMOVE", Nfs41WireOps.PutFh(directory), Nfs41WireOps.Remove("other.txt")).ConfigureAwait(false);
            NfsV41DelegatedOpen forLink = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            await ExpectDelayAndReturnAsync(fixture, holder, other, forLink, "LINK", Nfs41WireOps.PutFh(forLink.Handle), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutFh(directory), Nfs41WireOps.Link("linked.txt")).ConfigureAwait(false);
            NfsV41DelegatedOpen forRename = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            await ExpectDelayAndReturnAsync(fixture, holder, other, forRename, "RENAME", Nfs41WireOps.PutFh(directory), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("file.txt", "renamed.txt")).ConfigureAwait(false);

            // Write delegation: READ by another client conflicts.
            NfsV41DelegatedOpen writeDelegation = await NfsV41DelegationFixture.OpenAsync(holder, "renamed.txt", Both, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(writeDelegation.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "OPEN for write grants a write delegation, got " + writeDelegation.Type + ".");
            await ExpectDelayAndReturnAsync(fixture, holder, other, writeDelegation, "READ", Nfs41WireOps.PutFh(writeDelegation.Handle), Nfs41WireOps.Read(NfsV41DelegationFixture.Anonymous(), 0UL, 16U)).ConfigureAwait(false);
        }

        private static async Task ExpectDelayAndReturnAsync(NfsV41DelegationFixture fixture, Nfs41BackchannelTestClient holder, Nfs41BackchannelTestClient other, NfsV41DelegatedOpen delegated, string label, params nfs_argop4[] operations)
        {
            CancellationToken cancellationToken = CancellationToken.None;
            Nfs41WireAssert.True(delegated.DelegationStateId is not null, label + ": the holder has a delegation to recall.");
            int recallsBefore = holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count;
            COMPOUND4res delayed = await other.SendInSessionAsync(cancellationToken, operations).ConfigureAwait(false);
            Nfs41WireAssert.Final(delayed, nfsstat4.NFS4ERR_DELAY, label + " by another client of a delegated file");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > recallsBefore, _Wait, "CB_RECALL after " + label, cancellationToken).ConfigureAwait(false);
            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(delegated.Handle), NfsV41DelegationFixture.DelegReturn(delegated.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN after " + label);
            COMPOUND4res retried = await other.SendInSessionAsync(cancellationToken, operations).ConfigureAwait(false);
            Nfs41WireAssert.True(Nfs41WireTestClient.StatusOf(retried.resarray![retried.resarray.Length - 1]) != nfsstat4.NFS4ERR_DELAY, label + " proceeds once the delegation is returned.");
            await fixture.RunPassAsync(cancellationToken).ConfigureAwait(false);
        }

        private static async Task CbGetattrAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("getattr-holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("getattr-other", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Both, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "The holder gets a write delegation, got " + opened.Type + ".");
            Dictionary<uint, ulong> before = await GetSizeAndChangeAsync(holder, opened.Handle, cancellationToken).ConfigureAwait(false);
            ulong sc = before[3U];

            // Unmodified: cc == sc, so the server's own values stand.
            holder.SetAttributes(opened.Handle, sc, before[4U]);
            Dictionary<uint, ulong> unmodified = await GetSizeAndChangeEventuallyAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_GETATTR).Count > 0, "GETATTR of change and size asks the holder with CB_GETATTR.");
            Nfs41WireAssert.True(unmodified[3U] == sc && unmodified[4U] == before[4U], "An unmodified answer leaves the server's change and size.");

            // Modified: cc != sc, so the holder's size and a greater change are reported, greater again each time.
            holder.SetAttributes(opened.Handle, sc + 1UL, 4321UL);
            fixture.Wire.Clock.Advance(TimeSpan.FromSeconds(3));
            Dictionary<uint, ulong> modified = await GetSizeAndChangeEventuallyAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(modified[4U] == 4321UL, "A modified answer reports the holder's size, got " + modified[4U] + ".");
            Nfs41WireAssert.True(modified[3U] > sc, "A modified answer reports a change greater than sc.");
            Dictionary<uint, ulong> again = await GetSizeAndChangeEventuallyAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(again[3U] > modified[3U], "Each later report while modified is greater than the one before (nsc).");
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count == 0, "CB_GETATTR answered, so the delegation is not recalled.");
        }

        private static async Task<Dictionary<uint, ulong>> GetSizeAndChangeAsync(Nfs41BackchannelTestClient client, byte[] handle, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetAttr((1U << 3) | (1U << 4))).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4_OK, "GETATTR");
            return NfsV41ComplianceChecks.Decode(result.resarray![2].opgetattr!.resok4!.obj_attributes!);
        }

        private static async Task<Dictionary<uint, ulong>> GetSizeAndChangeEventuallyAsync(Nfs41BackchannelTestClient client, byte[] handle, CancellationToken cancellationToken)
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

        private static async Task RevocationAsync(CancellationToken cancellationToken)
        {
            TimeSpan lease = TimeSpan.FromSeconds(60);
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start(lease: lease);
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("revoke-holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("revoke-other", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "The holder gets a read delegation, got " + opened.Type + ".");
            stateid4 delegation = opened.DelegationStateId!;
            COMPOUND4res closed = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Close(opened.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(closed, nfsstat4.NFS4_OK, "CLOSE");

            byte[] otherOwner = fixture.NextOwner();
            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, otherOwner, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "The conflicting OPEN is delayed, got " + delayed.Status + ".");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL", cancellationToken).ConfigureAwait(false);

            // Not revoked before a lease period has passed since the recall.
            fixture.Wire.Clock.Advance(lease / 2);
            await holder.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            await other.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            fixture.Wire.Clock.Advance((lease / 2) - TimeSpan.FromSeconds(2));
            await fixture.RunPassAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res early = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Read(delegation, 0UL, 8U)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(early, nfsstat4.NFS4_OK, "READ with the recalled delegation before a lease period has passed");
            Nfs41WireAssert.True((NfsV41DelegationFixture.StatusFlags(early) & (uint)Nfs41Constants.SEQ4_STATUS_RECALLABLE_STATE_REVOKED) == 0U, "No revocation is reported before the lease period.");
            await other.SendInSessionAsync(cancellationToken).ConfigureAwait(false);

            fixture.Wire.Clock.Advance(TimeSpan.FromSeconds(3));
            await fixture.RunPassAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res revoked = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Read(delegation, 0UL, 8U)).ConfigureAwait(false);
            Nfs41WireAssert.True((NfsV41DelegationFixture.StatusFlags(revoked) & (uint)Nfs41Constants.SEQ4_STATUS_RECALLABLE_STATE_REVOKED) != 0U, "SEQUENCE reports SEQ4_STATUS_RECALLABLE_STATE_REVOKED after the revocation.");
            Nfs41WireAssert.Final(revoked, nfsstat4.NFS4ERR_DELEG_REVOKED, "READ with a revoked delegation stateid");
            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(delegation)).ConfigureAwait(false);
            Nfs41WireAssert.Final(returned, nfsstat4.NFS4ERR_DELEG_REVOKED, "DELEGRETURN of a revoked delegation");
            COMPOUND4res tested = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.TestStateIds(delegation)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(tested, nfsstat4.NFS4_OK, "TEST_STATEID");
            Nfs41WireAssert.True(tested.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes![0] == nfsstat4.NFS4ERR_DELEG_REVOKED, "TEST_STATEID reports the revoked delegation as NFS4ERR_DELEG_REVOKED.");
            NfsV41DelegatedOpen proceeds = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, otherOwner, cancellationToken).ConfigureAwait(false);
            proceeds.ExpectOk("The conflicting OPEN after the revocation");
            COMPOUND4res freed = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.FreeStateId(delegation)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(freed, nfsstat4.NFS4_OK, "FREE_STATEID of the revoked delegation");
            COMPOUND4res after = await holder.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True((NfsV41DelegationFixture.StatusFlags(after) & (uint)Nfs41Constants.SEQ4_STATUS_RECALLABLE_STATE_REVOKED) == 0U, "SEQ4_STATUS_RECALLABLE_STATE_REVOKED clears once the client freed the revoked stateid.");
        }

        private static async Task CbPathDownAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start(new NfsDelegationSettings { Enabled = true, CallbackTimeout = TimeSpan.FromMilliseconds(300) });
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("pathdown-holder", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("pathdown-other", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "The holder gets a read delegation, got " + opened.Type + ".");
            COMPOUND4res healthy = await holder.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True((NfsV41DelegationFixture.StatusFlags(healthy) & (uint)(Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN | Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN_SESSION)) == 0U, "A working backchannel reports no path down.");

            holder.Silent = true;
            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "The conflicting OPEN is delayed, got " + delayed.Status + ".");
            uint flags = 0U;
            DateTimeOffset deadline = DateTimeOffset.UtcNow + _Wait;
            while ((flags & (uint)Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN_SESSION) == 0U && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                flags = NfsV41DelegationFixture.StatusFlags(await holder.SendInSessionAsync(cancellationToken).ConfigureAwait(false));
            }

            Nfs41WireAssert.True((flags & (uint)Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN_SESSION) != 0U, "SEQUENCE reports SEQ4_STATUS_CB_PATH_DOWN_SESSION once a callback got no reply.");
            Nfs41WireAssert.True((flags & (uint)Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN) != 0U, "SEQUENCE reports SEQ4_STATUS_CB_PATH_DOWN when no session of the client has a working backchannel.");
            NfsV41DelegatedOpen refused = await NfsV41DelegationFixture.OpenAsync(holder, "other.txt", Read | WantRead, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            refused.ExpectOk("OPEN while the backchannel is down");
            Nfs41WireAssert.True(refused.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT, "No delegation is granted while the backchannel is down, got " + refused.Type + ".");
        }

        private static async Task WantDelegationAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("want", cancellationToken).ConfigureAwait(false);
            byte[] file = await NfsV41DelegationFixture.HandleAsync(client, "file.txt", cancellationToken).ConfigureAwait(false);
            byte[] directory = await NfsV41DelegationFixture.HandleAsync(client, "sub", cancellationToken).ConfigureAwait(false);
            COMPOUND4res invalid = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file), NfsV41DelegationFixture.WantDelegation(Read | WantNone, open_claim_type4.CLAIM_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(invalid, nfsstat4.NFS4ERR_INVAL, "WANT_DELEGATION with no want (WANT_NO_DELEG and share access are ignored)");
            COMPOUND4res granted = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(granted, nfsstat4.NFS4_OK, "WANT_DELEGATION of a read delegation");
            open_delegation4 delegation = granted.resarray![2].opwant_delegation!.wdr_resok4!;
            Nfs41WireAssert.True(delegation.delegation_type == open_delegation_type4.OPEN_DELEGATE_READ, "WANT_DELEGATION grants OPEN_DELEGATE_READ without an open, got " + delegation.delegation_type + ".");
            COMPOUND4res directoryWant = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directory), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(directoryWant, nfsstat4.NFS4_OK, "WANT_DELEGATION of a directory");
            open_delegation4 none = directoryWant.resarray![2].opwant_delegation!.wdr_resok4!;
            Nfs41WireAssert.True(none.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && none.od_whynone?.ond_why == why_no_delegation4.WND4_IS_DIR, "A directory is OPEN_DELEGATE_NONE_EXT with WND4_IS_DIR, never OPEN_DELEGATE_NONE.");
            COMPOUND4res previous = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_DELEG_PREV_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(previous, nfsstat4.NFS4ERR_NOTSUPP, "WANT_DELEGATION with CLAIM_DELEG_PREV_FH");
            COMPOUND4res returned = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file), NfsV41DelegationFixture.DelegReturn(delegation.read!.stateid!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN of the wanted delegation");
        }

        private static async Task ClaimDelegateCurAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("claim", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "A read delegation is granted, got " + opened.Type + ".");
            stateid4 delegation = opened.DelegationStateId!;
            openflag4 noCreate = new openflag4 { opentype = opentype4.OPEN4_NOCREATE };

            COMPOUND4res byHandle = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEG_CUR_FH, oc_delegate_stateid = delegation })).ConfigureAwait(false);
            Nfs41WireAssert.Compound(byHandle, nfsstat4.NFS4_OK, "OPEN with CLAIM_DELEG_CUR_FH");
            open_delegation_type4? reissued = byHandle.resarray![2].opopen!.resok4!.delegation!.delegation_type;
            Nfs41WireAssert.True(reissued == open_delegation_type4.OPEN_DELEGATE_NONE, "CLAIM_DELEG_CUR_FH grants no new delegation, got " + reissued + ".");

            byte[] directory = await NfsV41DelegationFixture.HandleAsync(client, string.Empty, cancellationToken).ConfigureAwait(false);
            COMPOUND4res byName = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_CUR, delegate_cur_info = new open_claim_delegate_cur4 { delegate_stateid = delegation, file = new component4 { Value = new utf8str_cs { Value = new utf8string { Value = System.Text.Encoding.UTF8.GetBytes("file.txt") } } } } })).ConfigureAwait(false);
            Nfs41WireAssert.Compound(byName, nfsstat4.NFS4_OK, "OPEN with CLAIM_DELEGATE_CUR");

            COMPOUND4res wrongStateId = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEG_CUR_FH, oc_delegate_stateid = opened.StateId })).ConfigureAwait(false);
            Nfs41WireAssert.Final(wrongStateId, nfsstat4.NFS4ERR_BAD_STATEID, "CLAIM_DELEG_CUR_FH with an open stateid");
            COMPOUND4res previousFh = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEG_PREV_FH })).ConfigureAwait(false);
            Nfs41WireAssert.Final(previousFh, nfsstat4.NFS4ERR_NOTSUPP, "CLAIM_DELEG_PREV_FH");
            COMPOUND4res previous = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.OpenWith(Read, 0U, fixture.NextOwner(), noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_PREV, file_delegate_prev = new component4 { Value = new utf8str_cs { Value = new utf8string { Value = System.Text.Encoding.UTF8.GetBytes("file.txt") } } } })).ConfigureAwait(false);
            Nfs41WireAssert.Final(previous, nfsstat4.NFS4ERR_NOTSUPP, "CLAIM_DELEGATE_PREV");
        }

        private static async Task RecallAnyAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start(new NfsDelegationSettings { Enabled = true, MaximumDelegationsPerClient = 1 });
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("recallany", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen first = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.Type == open_delegation_type4.OPEN_DELEGATE_READ, "The first delegation is granted, got " + first.Type + ".");
            NfsV41DelegatedOpen second = await NfsV41DelegationFixture.OpenAsync(client, "other.txt", Read | WantRead, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            second.ExpectOk("OPEN past the limit");
            Nfs41WireAssert.True(second.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && second.WhyNone == why_no_delegation4.WND4_RESOURCE, "Past the limit the OPEN is NONE_EXT with WND4_RESOURCE, got " + second.Type + "/" + second.WhyNone + ".");
            await client.WaitForAsync(() => client.CallsOf(nfs_cb_opnum4.OP_CB_RECALL_ANY).Count > 0, _Wait, "CB_RECALL_ANY", cancellationToken).ConfigureAwait(false);
            Nfs41BackchannelTestCall recallAny = client.CallsOf(nfs_cb_opnum4.OP_CB_RECALL_ANY)[0];
            uint mask = recallAny.Mask is { Length: > 0 } words ? words[0] : 0U;
            Nfs41WireAssert.True((mask & (1U << (int)Nfs41Constants.RCA4_TYPE_MASK_RDATA_DLG)) != 0U && (mask & (1U << (int)Nfs41Constants.RCA4_TYPE_MASK_WDATA_DLG)) != 0U, "CB_RECALL_ANY asks for read and write delegations.");
            Nfs41WireAssert.True(recallAny.Value == 0U, "CB_RECALL_ANY keeps at most half of the one delegation held, got " + recallAny.Value + ".");
        }

        private static async Task ExternalRecallAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient client = await fixture.ClientAsync("external", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(client, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "A read delegation is granted, got " + opened.Type + ".");
            NfsFileHandleTarget target = new NfsFileHandleTarget("/export", System.IO.Path.Combine(fixture.Root, "file.txt"));
            NfsDelegationRecallResult readRecall = await fixture.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(readRecall.IsClear, "A read from outside does not conflict with a read delegation.");
            NfsDelegationRecallResult recall = await fixture.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.External, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(recall.LocalOutstanding == 1 && !recall.IsClear, "The recall reports the delegation outstanding, got " + recall.LocalOutstanding + ".");
            await client.WaitForAsync(() => client.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL from RecallDelegationsAsync", cancellationToken).ConfigureAwait(false);
            COMPOUND4res returned = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), NfsV41DelegationFixture.DelegReturn(opened.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN");
            NfsDelegationRecallResult clear = await fixture.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.External, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(clear.IsClear, "After DELEGRETURN nothing is outstanding.");
        }

        private static async Task MinorVersion2Async(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationFixture fixture = NfsV41DelegationFixture.Start();
            Nfs41BackchannelTestClient holder = await fixture.ClientAsync("v42-holder", cancellationToken, minorVersion: 2U).ConfigureAwait(false);
            Nfs41BackchannelTestClient other = await fixture.ClientAsync("v42-other", cancellationToken, minorVersion: 2U).ConfigureAwait(false);
            NfsV41DelegatedOpen opened = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Read, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.Type == open_delegation_type4.OPEN_DELEGATE_READ, "An NFSv4.2 OPEN gets a read delegation, got " + opened.Type + ".");
            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, fixture.NextOwner(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "The conflicting NFSv4.2 OPEN is delayed, got " + delayed.Status + ".");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL)[0].MinorVersion == 2U, "CB_COMPOUND carries the session's minor version 2.");
        }

        private static async Task OffByDefaultAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("plain.txt", "plain");
            NfsV41ComplianceFile file = await harness.OpenFileAsync("plain.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(file.Handle.Length > 0, "The file opens.");
            byte[] handle = await harness.HandleOfAsync("plain.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res want = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), NfsV41DelegationFixture.WantDelegation(WantRead, open_claim_type4.CLAIM_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(want, nfsstat4.NFS4ERR_NOTSUPP, "WANT_DELEGATION with delegations off");
        }
    }
}
