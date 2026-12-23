namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 delegations through the callback program (RFC 7530 Sections 10.2 to 10.4, 16.6, 16.16, 16.28, 17 and 18):
    /// the CB_NULL probe of the SETCLIENTID callback path, CB_RECALL on conflicts, CB_GETATTR, revocation, RENEW with
    /// NFS4ERR_CB_PATH_DOWN, CLAIM_DELEGATE_CUR, reclaim with CLAIM_PREVIOUS, and the host recall entry point.
    /// </summary>
    internal static class Nfs40CallbackComplianceCases
    {
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ServerRaw("Callback.ProbeBeforeGrant", "RFC 7530 10.2, 10.4 and 16.34.4: the server probes the SETCLIENTID callback path with CB_NULL and grants a delegation only once it answered; a callback address nobody answers gets none; the permissions ACE grants nothing", Names("CB_NULL", "OPEN"), None.ToArray(), ProbeBeforeGrantAsync),
                ServerRaw("Callback.RecallOnOpen", "RFC 7530 10.4.4, 16.16.5, 17 and 18.2: another client's conflicting OPEN is NFS4ERR_DELAY while CB_COMPOUND (minor version 0, the SETCLIENTID callback_ident) carries CB_RECALL with the delegation stateid and filehandle; after DELEGRETURN the OPEN succeeds", Names("CB_COMPOUND", "CB_RECALL", "OPEN", "DELEGRETURN"), Names("OPEN:NFS4ERR_DELAY"), RecallOnOpenAsync),
                ServerRaw("Callback.RecallOnOperations", "RFC 7530 10.4.4 and 10.2: another client's WRITE, SETATTR, REMOVE and RENAME of a delegated file is NFS4ERR_DELAY and recalls the delegation; READ under a read delegation is not a conflict", Names("WRITE", "SETATTR", "REMOVE", "RENAME", "READ", "CB_RECALL"), Names("WRITE:NFS4ERR_DELAY", "SETATTR:NFS4ERR_DELAY", "REMOVE:NFS4ERR_DELAY", "RENAME:NFS4ERR_DELAY"), RecallOnOperationsAsync),
                ServerRaw("Callback.CbGetattr", "RFC 7530 10.4.3 and 18.1: GETATTR of size or change by another client while a write delegation is held asks the holder with CB_GETATTR; an unmodified answer leaves the server's values, a modified one reports the holder's size and a greater change each time", Names("CB_GETATTR", "GETATTR"), None.ToArray(), CbGetattrAsync),
                ServerRaw("Callback.Revocation", "RFC 7530 10.2, 10.4.6 and 10.5: a recalled delegation that is not returned is not revoked before lease_time has passed since the recall; then its stateid is no longer accepted and the conflicting OPEN proceeds", Names("DELEGRETURN", "OPEN"), None.ToArray(), RevocationAsync),
                ServerRaw("Callback.RenewCbPathDown", "RFC 7530 16.28.4 and 10.4.6: when a recall gets no reply the callback path is down, RENEW of a client holding delegations is NFS4ERR_CB_PATH_DOWN, and the delegation is not revoked while the client keeps renewing", Names("RENEW", "CB_RECALL"), Names("RENEW:NFS4ERR_CB_PATH_DOWN"), RenewCbPathDownAsync),
                ServerRaw("Callback.ClaimDelegateCur", "RFC 7530 16.16.5 and 10.2.1: OPEN with CLAIM_DELEGATE_CUR and the client's delegation stateid opens the file without a new delegation; another stateid is NFS4ERR_BAD_STATEID; CLAIM_DELEGATE_PREV is NFS4ERR_NOTSUPP", Names("OPEN"), Names("OPEN:NFS4ERR_BAD_STATEID", "OPEN:NFS4ERR_NOTSUPP"), ClaimDelegateCurAsync),
                ServerRaw("Callback.ReclaimDelegation", "RFC 7530 9.6.2, 10.2.1 and 16.16.5: during grace, CLAIM_PREVIOUS with delegate_type OPEN_DELEGATE_READ reclaims the open with a read delegation", Names("OPEN"), None.ToArray(), ReclaimDelegationAsync),
                ServerRaw("Callback.ExternalRecall", "OpenNfsServer.RecallDelegationsAsync recalls the NFSv4.0 delegations on a file with CB_RECALL and reports them outstanding until DELEGRETURN", Names("CB_RECALL"), None.ToArray(), ExternalRecallAsync),
            };
        }

        private static NfsDelegationSettings Settings(TimeSpan? callbackTimeout = null)
        {
            return new NfsDelegationSettings { Enabled = true, CallbackTimeout = callbackTimeout ?? TimeSpan.FromSeconds(2), RecallRetryInterval = TimeSpan.FromMilliseconds(200) };
        }

        private static async Task<Nfs40ComplianceClient> ClientAsync(Nfs40ComplianceServer server, TestNfs40CallbackListener listener, string name, CancellationToken cancellationToken)
        {
            Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("onfs-comp-v40-cb-" + name + "-" + Guid.NewGuid().ToString("N"), listener.CreateCallback(), cancellationToken).ConfigureAwait(false);
            await server.Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task<COMPOUND4res> OpenRawAsync(Nfs40ComplianceClient client, string name, string owner, uint seqid, uint access, CancellationToken cancellationToken)
        {
            return await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, owner, seqid, access, Nfs40Ops.DenyNone, name, false), Nfs40Ops.GetFh()).ConfigureAwait(false);
        }

        private static stateid4 DelegationOf(Nfs40OpenedFile opened)
        {
            stateid4? stateId = opened.OpenResult.delegation?.read?.stateid ?? opened.OpenResult.delegation?.write?.stateid;
            Nfs40Check.That(stateId is not null, "The OPEN granted a delegation, got " + opened.OpenResult.delegation?.delegation_type + ".");
            return stateId!;
        }

        private static stateid4 Anonymous()
        {
            return new stateid4 { seqid = 0U, other = new byte[12] };
        }

        private static async Task ProbeBeforeGrantAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings(TimeSpan.FromMilliseconds(500)));

            // A callback address with no listener: the probe fails and no delegation is granted.
            TcpListener closed = new TcpListener(IPAddress.Loopback, 0);
            closed.Start();
            int closedPort = ((IPEndPoint)closed.LocalEndpoint).Port;
            closed.Stop();
            await using Nfs40ComplianceClient unreachable = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            cb_client4 nowhere = new cb_client4 { cb_program = TestNfs40CallbackListener.Program, cb_location = new clientaddr4 { r_netid = "tcp", r_addr = "127.0.0.1." + (closedPort >> 8) + "." + (closedPort & 0xFF) } };
            await unreachable.EstablishAsync("onfs-comp-v40-cb-nowhere-" + Guid.NewGuid().ToString("N"), nowhere, cancellationToken).ConfigureAwait(false);
            await server.Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile refused = await unreachable.OpenAsync(string.Empty, "file.txt", "nowhere-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(refused.OpenResult.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "Without an answering callback path no delegation is granted (RFC 7530 10.2).");

            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            int probes = listener.NullCount;
            await using Nfs40ComplianceClient client = await ClientAsync(server, listener, "probe", cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(listener.NullCount > probes, "The server sent CB_NULL to the SETCLIENTID callback address.");
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "probe-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(opened.OpenResult.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_READ, "Once CB_NULL answered, OPEN for read grants OPEN_DELEGATE_READ, got " + opened.OpenResult.delegation?.delegation_type + ".");
            nfsace4? permissions = opened.OpenResult.delegation?.read?.permissions;
            Nfs40Check.That(permissions?.access_mask?.Value == 0U, "The delegation's permissions ACE lets no one skip ACCESS at the server (RFC 7530 10.4).");
        }

        private static async Task RecallOnOpenAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await ClientAsync(server, listener, "holder", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient other = await ClientAsync(server, listener, "other", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await holder.OpenAsync(string.Empty, "file.txt", "holder-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 delegation = DelegationOf(opened);

            Nfs40Check.Fails(await OpenRawAsync(other, "file.txt", "other-owner", 0U, Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_DELAY, "A conflicting OPEN while the delegation is recalled");
            TestNfs40CallbackCall? recall = await listener.WaitForRecallAsync(opened.Handle, _Wait, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(recall is not null, "The server sent CB_RECALL to the holder's callback path.");
            Nfs40Check.That(recall!.StateId?.other is byte[] other1 && other1.SequenceEqual(delegation.other!), "CB_RECALL names the delegation stateid.");
            Nfs40Check.That(recall.MinorVersion == 0U, "CB_COMPOUND carries minor version 0 (RFC 7530 18.2).");
            Nfs40Check.That(recall.CallbackIdent == 1U, "CB_COMPOUND carries the callback_ident from SETCLIENTID (RFC 7530 16.33.4).");

            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(delegation)).ConfigureAwait(false), "DELEGRETURN after CB_RECALL");
            // RFC 7530 9.1.7: NFS4ERR_DELAY is not one of the errors that leave the open-owner seqid unchanged.
            Nfs40Check.Ok(await OpenRawAsync(other, "file.txt", "other-owner", 1U, Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false), "The OPEN after DELEGRETURN");
        }

        private static async Task RecallOnOperationsAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await ClientAsync(server, listener, "ops-holder", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient other = await ClientAsync(server, listener, "ops-other", cancellationToken).ConfigureAwait(false);
            File.WriteAllText(server.HostPath("victim.txt"), "victim");
            byte[] root = await other.GetHandleAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            uint seqid = 0U;

            Nfs40OpenedFile reading = await holder.OpenAsync(string.Empty, "file.txt", "ops-owner-1", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await other.SendAsync(cancellationToken, Nfs40Ops.PutFh(reading.Handle), Nfs40Ops.Read(Anonymous(), 0UL, 8U)).ConfigureAwait(false), "READ by another client under a read delegation");
            await ExpectDelayAndReturnAsync(listener, holder, other, reading, "WRITE", nfs_opnum4.OP_WRITE, cancellationToken, Nfs40Ops.PutFh(reading.Handle), Nfs40Ops.Write(Anonymous(), 0UL, stable_how4.FILE_SYNC4, new byte[] { 66 })).ConfigureAwait(false);

            Nfs40OpenedFile forSetattr = await holder.OpenAsync(string.Empty, "file.txt", "ops-owner-2", seqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            fattr4 size = new fattr4 { attrmask = new bitmap4 { Value = new[] { 1U << 4 } }, attr_vals = new attrlist4 { Value = new byte[] { 0, 0, 0, 0, 0, 0, 0, 3 } } };
            await ExpectDelayAndReturnAsync(listener, holder, other, forSetattr, "SETATTR", nfs_opnum4.OP_SETATTR, cancellationToken, Nfs40Ops.PutFh(forSetattr.Handle), Nfs40Ops.SetAttr(Anonymous(), size)).ConfigureAwait(false);

            Nfs40OpenedFile forRename = await holder.OpenAsync(string.Empty, "file.txt", "ops-owner-3", seqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            await ExpectDelayAndReturnAsync(listener, holder, other, forRename, "RENAME", nfs_opnum4.OP_RENAME, cancellationToken, Nfs40Ops.PutFh(root), Nfs40Ops.SaveFh(), Nfs40Ops.Rename("file.txt", "moved.txt")).ConfigureAwait(false);

            Nfs40OpenedFile forRemove = await holder.OpenAsync(string.Empty, "victim.txt", "ops-owner-4", seqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            await ExpectDelayAndReturnAsync(listener, holder, other, forRemove, "REMOVE", nfs_opnum4.OP_REMOVE, cancellationToken, Nfs40Ops.PutFh(root), Nfs40Ops.Remove("victim.txt")).ConfigureAwait(false);
        }

        private static async Task ExpectDelayAndReturnAsync(TestNfs40CallbackListener listener, Nfs40ComplianceClient holder, Nfs40ComplianceClient other, Nfs40OpenedFile delegated, string label, nfs_opnum4 operation, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            stateid4 delegation = DelegationOf(delegated);
            int recallsBefore = listener.CallsFor(delegated.Handle).Count(call => call.Operation == nfs_cb_opnum4.OP_CB_RECALL);
            Nfs40Check.Fails(await other.SendAsync(cancellationToken, operations).ConfigureAwait(false), operation, nfsstat4.NFS4ERR_DELAY, label + " by another client of a delegated file");
            DateTimeOffset deadline = DateTimeOffset.UtcNow + _Wait;
            while (listener.CallsFor(delegated.Handle).Count(call => call.Operation == nfs_cb_opnum4.OP_CB_RECALL) <= recallsBefore)
            {
                Nfs40Check.That(DateTimeOffset.UtcNow < deadline, "CB_RECALL after " + label + ".");
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(delegated.Handle), Nfs40Ops.DelegReturn(delegation)).ConfigureAwait(false), "DELEGRETURN after " + label);
            COMPOUND4res retried = await other.SendAsync(cancellationToken, operations).ConfigureAwait(false);
            Nfs40Check.That(Nfs40Ops.StatusOf(Nfs40Check.Last(retried)) != nfsstat4.NFS4ERR_DELAY, label + " proceeds once the delegation is returned.");
        }

        private static async Task CbGetattrAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await ClientAsync(server, listener, "getattr-holder", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient other = await ClientAsync(server, listener, "getattr-other", cancellationToken).ConfigureAwait(false);
            byte[] handle = await other.GetHandleAsync("file.txt", cancellationToken).ConfigureAwait(false);
            Dictionary<int, ulong> before = await SizeAndChangeAsync(other, handle, cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await holder.OpenAsync(string.Empty, "file.txt", "getattr-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(opened.OpenResult.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_WRITE, "OPEN for write grants OPEN_DELEGATE_WRITE, got " + opened.OpenResult.delegation?.delegation_type + ".");

            listener.SetAttributes(opened.Handle, before[3], before[4]);
            Dictionary<int, ulong> unmodified = await SizeAndChangeAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(listener.CallsFor(opened.Handle).Any(call => call.Operation == nfs_cb_opnum4.OP_CB_GETATTR), "GETATTR of size and change asks the holder with CB_GETATTR.");
            Nfs40Check.That(unmodified[4] == before[4] && unmodified[3] == before[3], "An unmodified answer leaves the server's size and change.");

            listener.SetAttributes(opened.Handle, before[3] + 1UL, 9876UL);
            Dictionary<int, ulong> modified = await SizeAndChangeAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(modified[4] == 9876UL, "A modified answer reports the holder's size, got " + modified[4] + ".");
            Nfs40Check.That(modified[3] > before[3], "A modified answer reports a greater change.");
            Dictionary<int, ulong> again = await SizeAndChangeAsync(other, opened.Handle, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(again[3] > modified[3], "Each later report while modified is greater than the one before.");
        }

        private static async Task<Dictionary<int, ulong>> SizeAndChangeAsync(Nfs40ComplianceClient client, byte[] handle, CancellationToken cancellationToken)
        {
            for (int attempt = 0; attempt < 50; attempt++)
            {
                COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.GetAttr(3, 4)).ConfigureAwait(false);
                if (result.status == nfsstat4.NFS4_OK)
                {
                    byte[] values = Nfs40Check.Last(result).opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!;
                    return new Dictionary<int, ulong>
                    {
                        [3] = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(values.AsSpan(0, 8)),
                        [4] = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(values.AsSpan(8, 8)),
                    };
                }

                Nfs40Check.Fails(result, nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_DELAY, "GETATTR while a write delegation is held");
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }

            throw new TimeoutException("GETATTR stayed NFS4ERR_DELAY.");
        }

        private static async Task RevocationAsync(CancellationToken cancellationToken)
        {
            TimeSpan lease = TimeSpan.FromSeconds(60);
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings(), lease);
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await ClientAsync(server, listener, "revoke-holder", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient other = await ClientAsync(server, listener, "revoke-other", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await holder.OpenAsync(string.Empty, "file.txt", "revoke-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 delegation = DelegationOf(opened);
            Nfs40Check.Fails(await OpenRawAsync(other, "file.txt", "revoke-other-owner", 0U, Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_DELAY, "The conflicting OPEN");
            Nfs40Check.That(await listener.WaitForRecallAsync(opened.Handle, _Wait, cancellationToken).ConfigureAwait(false) is not null, "CB_RECALL was sent.");

            server.Clock.Advance(lease / 2);
            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.Renew(holder.ClientId)).ConfigureAwait(false), "RENEW with a working callback path");
            Nfs40Check.Ok(await other.SendAsync(cancellationToken, Nfs40Ops.Renew(other.ClientId)).ConfigureAwait(false), "RENEW of the other client");
            server.Clock.Advance((lease / 2) - TimeSpan.FromSeconds(2));
            await server.Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(delegation, 0UL, 4U)).ConfigureAwait(false), "READ with the recalled delegation before lease_time has passed");

            server.Clock.Advance(TimeSpan.FromSeconds(3));
            await server.Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res revoked = await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(delegation, 0UL, 4U)).ConfigureAwait(false);
            nfsstat4 status = Nfs40Ops.StatusOf(Nfs40Check.Last(revoked));
            Nfs40Check.That(status == nfsstat4.NFS4ERR_BAD_STATEID || status == nfsstat4.NFS4ERR_ADMIN_REVOKED || status == nfsstat4.NFS4ERR_EXPIRED, "A revoked delegation stateid is refused with one of the errors of RFC 7530 10.5, got " + status + ".");
            Nfs40Check.Ok(await OpenRawAsync(other, "file.txt", "revoke-other-owner", 1U, Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false), "The conflicting OPEN after the revocation");
        }

        private static async Task RenewCbPathDownAsync(CancellationToken cancellationToken)
        {
            TimeSpan lease = TimeSpan.FromSeconds(60);
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings(TimeSpan.FromMilliseconds(300)), lease);
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await ClientAsync(server, listener, "pathdown-holder", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient other = await ClientAsync(server, listener, "pathdown-other", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await holder.OpenAsync(string.Empty, "file.txt", "pathdown-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 delegation = DelegationOf(opened);
            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.Renew(holder.ClientId)).ConfigureAwait(false), "RENEW while the callback path works");

            listener.Silent = true;
            Nfs40Check.Fails(await OpenRawAsync(other, "file.txt", "pathdown-other-owner", 0U, Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_DELAY, "The conflicting OPEN");
            nfsstat4 renewed = nfsstat4.NFS4_OK;
            DateTimeOffset deadline = DateTimeOffset.UtcNow + _Wait;
            while (renewed != nfsstat4.NFS4ERR_CB_PATH_DOWN && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                renewed = Nfs40Ops.StatusOf(Nfs40Check.Last(await holder.SendAsync(cancellationToken, Nfs40Ops.Renew(holder.ClientId)).ConfigureAwait(false)));
            }

            Nfs40Check.That(renewed == nfsstat4.NFS4ERR_CB_PATH_DOWN, "RENEW is NFS4ERR_CB_PATH_DOWN once the recall got no reply, got " + renewed + ".");

            // The recall was sent at about the clock's start; lease_time later, the client renewed with CB_PATH_DOWN.
            server.Clock.Advance(lease - TimeSpan.FromSeconds(5));
            Nfs40Check.Fails(await holder.SendAsync(cancellationToken, Nfs40Ops.Renew(holder.ClientId)).ConfigureAwait(false), nfs_opnum4.OP_RENEW, nfsstat4.NFS4ERR_CB_PATH_DOWN, "RENEW while the callback path is down");
            Nfs40Check.Ok(await other.SendAsync(cancellationToken, Nfs40Ops.Renew(other.ClientId)).ConfigureAwait(false), "RENEW of the other client");
            server.Clock.Advance(TimeSpan.FromSeconds(10));
            await server.Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(delegation, 0UL, 4U)).ConfigureAwait(false), "The delegation is not revoked while the client renews after NFS4ERR_CB_PATH_DOWN (RFC 7530 10.4.6)");
        }

        private static async Task ClaimDelegateCurAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient client = await ClientAsync(server, listener, "claim", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "claim-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 delegation = DelegationOf(opened);
            openflag4 noCreate = new openflag4 { opentype = opentype4.OPEN4_NOCREATE };
            component4 name = new component4 { Value = new utf8str_cs { Value = new utf8string { Value = System.Text.Encoding.UTF8.GetBytes("file.txt") } } };

            COMPOUND4res current = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "claim-owner-2", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_CUR, delegate_cur_info = new open_claim_delegate_cur4 { delegate_stateid = delegation, file = name } })).ConfigureAwait(false);
            Nfs40Check.Ok(current, "OPEN with CLAIM_DELEGATE_CUR");
            Nfs40Check.That(Nfs40Check.Find(current, nfs_opnum4.OP_OPEN).opopen!.resok4!.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "CLAIM_DELEGATE_CUR grants no new delegation.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "claim-owner-3", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_CUR, delegate_cur_info = new open_claim_delegate_cur4 { delegate_stateid = opened.StateId, file = name } })).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BAD_STATEID, "CLAIM_DELEGATE_CUR with an open stateid");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "claim-owner-4", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_PREV, file_delegate_prev = name })).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOTSUPP, "CLAIM_DELEGATE_PREV");
        }

        private static async Task ReclaimDelegationAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient client = await ClientAsync(server, listener, "reclaim", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "reclaim-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            DelegationOf(opened);
            server.Service.SimulateRecovery();
            Nfs40Check.That(server.Service.IsGracePeriodActive(), "The grace period is active after recovery.");
            openflag4 noCreate = new openflag4 { opentype = opentype4.OPEN4_NOCREATE };
            open_claim4 previous = new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_READ };
            COMPOUND4res reclaimed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenWith(client.ClientId, "reclaim-owner", opened.NextSeqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, noCreate, previous)).ConfigureAwait(false);
            Nfs40Check.Ok(reclaimed, "A reclaim OPEN with delegate_type OPEN_DELEGATE_READ");
            open_delegation4? delegation = Nfs40Check.Find(reclaimed, nfs_opnum4.OP_OPEN).opopen!.resok4!.delegation;
            Nfs40Check.That(delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_READ, "The reclaim returns the read delegation (RFC 7530 10.2.1), got " + delegation?.delegation_type + ".");
        }

        private static async Task ExternalRecallAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.StartWithDelegations(Settings());
            using TestNfs40CallbackListener listener = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient client = await ClientAsync(server, listener, "external", cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "external-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 delegation = DelegationOf(opened);
            NfsFileHandleTarget target = new NfsFileHandleTarget("/", server.HostPath("file.txt"));
            NfsDelegationRecallResult readOnly = await server.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(readOnly.IsClear, "A read from outside does not conflict with a read delegation.");
            NfsDelegationRecallResult recall = await server.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.External, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(recall.LocalOutstanding == 1, "The recall reports the delegation outstanding, got " + recall.LocalOutstanding + ".");
            Nfs40Check.That(await listener.WaitForRecallAsync(opened.Handle, _Wait, cancellationToken).ConfigureAwait(false) is not null, "CB_RECALL was sent.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(delegation)).ConfigureAwait(false), "DELEGRETURN");
            NfsDelegationRecallResult clear = await server.Server.RecallDelegationsAsync(target, NfsDelegationRecallReason.External, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(clear.IsClear, "After DELEGRETURN nothing is outstanding.");
        }
    }
}
