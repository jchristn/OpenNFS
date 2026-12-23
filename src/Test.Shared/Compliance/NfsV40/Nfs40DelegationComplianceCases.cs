namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 delegations, the declined operations DELEGPURGE and OPENATTR, the grace period, and the callback program
    /// (RFC 7530 Sections 10, 16.5, 16.6, 16.17, 9.6.2, 17 and 18).
    /// </summary>
    internal static class Nfs40DelegationComplianceCases
    {
        private static readonly string[] CallbackEntries = new string[] { "CB_NULL", "CB_COMPOUND", "CB_GETATTR", "CB_RECALL", "CB_ILLEGAL" };

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ServerRaw("DelegReturnPositive", "RFC 7530 16.6: with a delegation host, OPEN for read grants OPEN_DELEGATE_READ and DELEGRETURN of its stateid succeeds; a second DELEGRETURN is NFS4ERR_BAD_STATEID", Names("DELEGRETURN", "OPEN"), Names("DELEGRETURN:NFS4ERR_BAD_STATEID"), DelegReturnPositiveAsync),
                Server("DelegReturnErrors", "RFC 7530 16.6: DELEGRETURN of a stateid that is not a delegation is NFS4ERR_BAD_STATEID; without a filehandle NFS4ERR_NOFILEHANDLE", Names("DELEGRETURN"), Names("DELEGRETURN:NFS4ERR_BAD_STATEID", "DELEGRETURN:NFS4ERR_NOFILEHANDLE"), DelegReturnErrorsAsync),
                Server("DelegPurgeDeclined", "RFC 7530 16.5.4: a server that does not support CLAIM_DELEGATE_PREV answers DELEGPURGE with NFS4ERR_NOTSUPP", Names("DELEGPURGE"), Names("DELEGPURGE:NFS4ERR_NOTSUPP"), DelegPurgeAsync),
                Server("OpenAttrDeclined", "RFC 7530 16.17.4: without named attributes OPENATTR is NFS4ERR_NOTSUPP on files and directories; without a filehandle NFS4ERR_NOFILEHANDLE", Names("OPENATTR"), Names("OPENATTR:NFS4ERR_NOTSUPP", "OPENATTR:NFS4ERR_NOFILEHANDLE"), OpenAttrAsync),
                Server("GracePeriod", "RFC 7530 9.6.2: during grace a non-reclaim OPEN, LOCK or LOCKT is NFS4ERR_GRACE, a reclaim of state the client did not hold is NFS4ERR_RECLAIM_BAD, a reclaim OPEN succeeds; after grace a reclaim is NFS4ERR_NO_GRACE", Names("OPEN", "LOCK", "LOCKT"), Names("OPEN:NFS4ERR_GRACE", "OPEN:NFS4ERR_RECLAIM_BAD", "OPEN:NFS4ERR_NO_GRACE", "LOCK:NFS4ERR_GRACE", "LOCKT:NFS4ERR_GRACE"), GracePeriodAsync),
                Server("NoCallbackPathNeeded", "RFC 7530 10.2: a server that does not send callbacks must not grant delegations; the default server answers every OPEN with OPEN_DELEGATE_NONE", Names(CallbackEntries), Names(), NoCallbackPathNeededAsync),
                ServerRaw("CallbackProgram", "RFC 7530 17 and 18: the server calls the client's callback program (CB_NULL to probe, CB_COMPOUND with CB_RECALL and CB_GETATTR) to recall delegations", Names(CallbackEntries), Names(), cancellationToken => Task.CompletedTask, KnownViolations.NoCallbacks),
            };
        }

        private static async Task DelegReturnPositiveAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithReadDelegation(out TestNfsDelegations delegations);
            await using Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            _ = await client.EstablishAsync("onfs-comp-v40-delegation", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "delegation-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            open_delegation4 delegation = opened.OpenResult.delegation!;
            Nfs40Check.That(delegation.delegation_type == open_delegation_type4.OPEN_DELEGATE_READ, "OPEN for read grants OPEN_DELEGATE_READ when the host allows it, got " + delegation.delegation_type + ".");
            stateid4 delegationState = delegation.read!.stateid!;
            Nfs40Check.That(!delegationState.other.AsSpan().SequenceEqual(opened.StateId.other), "The delegation stateid differs from the open stateid.");
            Nfs40Check.That(delegation.read.permissions is not null, "OPEN_DELEGATE_READ carries the permissions ACE.");

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(delegationState, 0UL, 5U)).ConfigureAwait(false), "READ with the delegation stateid");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(delegationState)).ConfigureAwait(false), "DELEGRETURN");
            Nfs40Check.That(delegations.WasReturned(server.HostPath("file.txt")), "The host saw the return.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(delegationState)).ConfigureAwait(false), nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_BAD_STATEID, "A second DELEGRETURN of the same stateid");
        }

        private static async Task DelegReturnErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "no-delegation-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(opened.StateId)).ConfigureAwait(false), nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_BAD_STATEID, "DELEGRETURN of an open stateid");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(Nfs40OpenComplianceCases.Unissued(opened.StateId, 2))).ConfigureAwait(false), nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_BAD_STATEID, "DELEGRETURN of a stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.DelegReturn(opened.StateId)).ConfigureAwait(false), nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_NOFILEHANDLE, "DELEGRETURN without a filehandle");
        }

        private static async Task DelegPurgeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.DelegPurge(client.ClientId)).ConfigureAwait(false), nfs_opnum4.OP_DELEGPURGE, nfsstat4.NFS4ERR_NOTSUPP, "DELEGPURGE");
        }

        private static async Task OpenAttrAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.OpenAttr(false)).ConfigureAwait(false), nfs_opnum4.OP_OPENATTR, nfsstat4.NFS4ERR_NOTSUPP, "OPENATTR of a file");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.OpenAttr(true)).ConfigureAwait(false), nfs_opnum4.OP_OPENATTR, nfsstat4.NFS4ERR_NOTSUPP, "OPENATTR createdir of a directory");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "file.txt")).ConfigureAwait(false), "CREATE symlink");
            Nfs40Check.Fails(await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.OpenAttr(false)).ConfigureAwait(false), nfs_opnum4.OP_OPENATTR, nfsstat4.NFS4ERR_NOTSUPP, "OPENATTR of a symbolic link");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.OpenAttr(false)).ConfigureAwait(false), nfs_opnum4.OP_OPENATTR, nfsstat4.NFS4ERR_NOFILEHANDLE, "OPENATTR without a filehandle");
        }

        private static async Task GracePeriodAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "grace-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 4UL, opened.StateId, opened.NextSeqid++, client.ClientId, "grace-lock-owner", 0U)).ConfigureAwait(false), "LOCK before recovery");
            server.Service.SimulateRecovery();
            Nfs40Check.That(server.Service.IsGracePeriodActive(), "The grace period is active after recovery.");

            uint seqid = opened.NextSeqid;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "grace-owner", seqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_GRACE, "A non-reclaim OPEN during grace");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, 4UL, client.ClientId, "observer")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_GRACE, "LOCKT during grace");

            open_claim4 previous = new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE };
            openflag4 noCreate = new openflag4 { opentype = opentype4.OPEN4_NOCREATE };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenWith(client.ClientId, "stranger-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, previous)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_RECLAIM_BAD, "A reclaim by an owner that held no state");
            COMPOUND4res reclaimed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenWith(client.ClientId, "grace-owner", seqid++, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, noCreate, previous)).ConfigureAwait(false);
            Nfs40Check.Ok(reclaimed, "A reclaim OPEN (CLAIM_PREVIOUS) during grace");
            stateid4 reclaimedState = reclaimed.resarray![1].opopen!.resok4!.stateid!;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 8UL, 4UL, reclaimedState, seqid++, client.ClientId, "grace-new-lock-owner", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_GRACE, "A non-reclaim LOCK during grace");

            server.Clock.Advance(TimeSpan.FromSeconds(31));
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.Renew(client.ClientId)).ConfigureAwait(false), "RENEW after grace");
            Nfs40Check.That(!server.Service.IsGracePeriodActive(), "The grace period ended.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenWith(client.ClientId, "grace-owner", seqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, previous)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NO_GRACE, "A reclaim OPEN after grace");
        }

        private static async Task NoCallbackPathNeededAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile read = await client.OpenAsync(string.Empty, "file.txt", "cb-reader", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile write = await client.OpenAsync(string.Empty, "fresh.txt", "cb-writer", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, true, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(read.OpenResult.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "OPEN for read grants no delegation.");
            Nfs40Check.That(write.OpenResult.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "OPEN for write grants no delegation.");
        }
    }
}
