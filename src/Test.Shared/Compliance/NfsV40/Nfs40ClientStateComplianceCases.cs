namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 client ID and lease operations: SETCLIENTID, SETCLIENTID_CONFIRM and RENEW (RFC 7530 Sections 16.33,
    /// 16.34, 16.28 and 9.5), with lease expiry and the grace period (9.6).
    /// </summary>
    internal static class Nfs40ClientStateComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ServerRaw("SetClientIdAndConfirm", "RFC 7530 16.33 and 16.34: SETCLIENTID returns a client ID and an 8-byte confirm verifier; SETCLIENTID_CONFIRM with them succeeds and the client ID then holds state", Names("SETCLIENTID", "SETCLIENTID_CONFIRM"), Names(), SetClientIdAndConfirmAsync),
                Server("SetClientIdConfirmErrors", "RFC 7530 16.34: SETCLIENTID_CONFIRM with a wrong verifier or an unknown client ID is NFS4ERR_STALE_CLIENTID", Names("SETCLIENTID_CONFIRM"), Names("SETCLIENTID_CONFIRM:NFS4ERR_STALE_CLIENTID"), SetClientIdConfirmErrorsAsync),
                ServerRaw("SetClientIdInUse", "RFC 7530 16.33.5: SETCLIENTID for a confirmed client string from another principal is NFS4ERR_CLID_INUSE", Names("SETCLIENTID"), Names("SETCLIENTID:NFS4ERR_CLID_INUSE"), cancellationToken => WithServerAsync(SetClientIdInUseAsync, cancellationToken), KnownViolations.ClientIdInUse),
                Server("RenewPositiveAndErrors", "RFC 7530 16.28: RENEW of a confirmed client ID succeeds; an unknown client ID is NFS4ERR_STALE_CLIENTID", Names("RENEW"), Names("RENEW:NFS4ERR_STALE_CLIENTID"), RenewAsync),
                ServerRaw("LeaseExpiry", "RFC 7530 9.5 and 9.6.3: after the lease ends without renewal the client ID is NFS4ERR_EXPIRED or NFS4ERR_STALE_CLIENTID and its stateids are no longer valid", Names("RENEW", "READ"), Names("RENEW:NFS4ERR_EXPIRED", "READ:NFS4ERR_EXPIRED"), cancellationToken => WithServerAsync(LeaseExpiryAsync, cancellationToken), KnownViolations.ReadUnknownStateId),
                Server("RenewKeepsLease", "RFC 7530 9.5: RENEW and stateful operations extend the lease, so state outlives several lease periods while renewed", Names("RENEW"), Names(), RenewKeepsLeaseAsync),
            };
        }

        private static async Task SetClientIdAndConfirmAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.Start();
            await using Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            byte[] verifier = Encoding.ASCII.GetBytes("verifier");
            COMPOUND4res set = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientId("onfs-comp-v40-setclientid", verifier)).ConfigureAwait(false);
            Nfs40Check.Ok(set, "SETCLIENTID");
            SETCLIENTID4resok resok = set.resarray![0].opsetclientid!.resok4!;
            Nfs40Check.That(resok.clientid!.Value != 0UL, "The client ID is not zero.");
            Nfs40Check.That(resok.setclientid_confirm?.Value?.Length == 8, "The confirm verifier is 8 bytes.");

            COMPOUND4res unconfirmedOpen = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(resok.clientid.Value, "owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Fails(unconfirmedOpen, nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_STALE_CLIENTID, "OPEN with an unconfirmed client ID");

            COMPOUND4res confirm = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(resok.clientid.Value, resok.setclientid_confirm!.Value!)).ConfigureAwait(false);
            Nfs40Check.Ok(confirm, "SETCLIENTID_CONFIRM");
            COMPOUND4res again = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(resok.clientid.Value, resok.setclientid_confirm.Value!)).ConfigureAwait(false);
            Nfs40Check.Ok(again, "A repeated SETCLIENTID_CONFIRM is answered as before (RFC 7530 16.34.5)");
            COMPOUND4res renew = await client.SendAsync(cancellationToken, Nfs40Ops.Renew(resok.clientid.Value)).ConfigureAwait(false);
            Nfs40Check.Ok(renew, "RENEW of the confirmed client ID");

            COMPOUND4res same = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientId("onfs-comp-v40-setclientid", verifier)).ConfigureAwait(false);
            Nfs40Check.Ok(same, "SETCLIENTID again with the same verifier (callback update)");
            Nfs40Check.That(same.resarray![0].opsetclientid!.resok4!.clientid!.Value == resok.clientid.Value, "The same client string and verifier keep the client ID (RFC 7530 16.33.5).");
        }

        private static async Task SetClientIdConfirmErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res set = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientId("onfs-comp-v40-other", Encoding.ASCII.GetBytes("verif002"))).ConfigureAwait(false);
            Nfs40Check.Ok(set, "SETCLIENTID");
            SETCLIENTID4resok resok = set.resarray![0].opsetclientid!.resok4!;
            byte[] wrong = (byte[])resok.setclientid_confirm!.Value!.Clone();
            wrong[0] ^= 0xFF;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(resok.clientid!.Value, wrong)).ConfigureAwait(false), nfs_opnum4.OP_SETCLIENTID_CONFIRM, nfsstat4.NFS4ERR_STALE_CLIENTID, "SETCLIENTID_CONFIRM with a wrong verifier");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(0x0BADC0DE0BADC0DEUL, resok.setclientid_confirm.Value!)).ConfigureAwait(false), nfs_opnum4.OP_SETCLIENTID_CONFIRM, nfsstat4.NFS4ERR_STALE_CLIENTID, "SETCLIENTID_CONFIRM of an unknown client ID");
        }

        private static async Task SetClientIdInUseAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceClient owner = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            owner.Uid = 1000U;
            owner.Gid = 1000U;
            _ = await owner.EstablishAsync("onfs-comp-v40-shared-string", cancellationToken).ConfigureAwait(false);
            COMPOUND4res open = await owner.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(owner.ClientId, "holder", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(open, "OPEN by the first principal");

            await using Nfs40ComplianceClient other = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            other.Uid = 2000U;
            other.Gid = 2000U;
            COMPOUND4res inUse = await other.SendAsync(cancellationToken, Nfs40Ops.SetClientId("onfs-comp-v40-shared-string", Encoding.ASCII.GetBytes("verif003"))).ConfigureAwait(false);
            Nfs40Check.Fails(inUse, nfs_opnum4.OP_SETCLIENTID, nfsstat4.NFS4ERR_CLID_INUSE, "SETCLIENTID of a confirmed client string by another principal");
            Nfs40Check.That(Nfs40Check.Last(inUse).opsetclientid!.client_using is not null, "NFS4ERR_CLID_INUSE returns the client_using address.");
        }

        private static async Task RenewAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.Renew(client.ClientId)).ConfigureAwait(false), "RENEW");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Renew(0x1234567812345678UL)).ConfigureAwait(false), nfs_opnum4.OP_RENEW, nfsstat4.NFS4ERR_STALE_CLIENTID, "RENEW of an unknown client ID");
        }

        private static async Task LeaseExpiryAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "expiring-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            server.Clock.Advance(server.Lease + server.Lease + TimeSpan.FromSeconds(1));
            COMPOUND4res read = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 0UL, 5U)).ConfigureAwait(false);
            nfsstat4 readStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(read));
            Nfs40Check.That(
                readStatus == nfsstat4.NFS4ERR_EXPIRED || readStatus == nfsstat4.NFS4ERR_BAD_STATEID || readStatus == nfsstat4.NFS4ERR_STALE_STATEID,
                "READ with a stateid of an expired lease is NFS4ERR_EXPIRED (RFC 7530 9.6.3), got " + readStatus + ".");
            COMPOUND4res renew = await client.SendAsync(cancellationToken, Nfs40Ops.Renew(client.ClientId)).ConfigureAwait(false);
            nfsstat4 renewStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(renew));
            Nfs40Check.That(renewStatus == nfsstat4.NFS4ERR_EXPIRED || renewStatus == nfsstat4.NFS4ERR_STALE_CLIENTID, "RENEW after the lease ended is NFS4ERR_EXPIRED or NFS4ERR_STALE_CLIENTID, got " + renewStatus + ".");

            ulong fresh = await client.EstablishAsync("onfs-comp-v40-after-expiry", cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(fresh != 0UL, "A new client ID can be established after expiry.");
            Nfs40OpenedFile reopened = await client.OpenAsync(string.Empty, "file.txt", "expiring-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(reopened.StateId.other is not null, "The file reopens under the new client ID.");
        }

        private static async Task RenewKeepsLeaseAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "renewing-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            TimeSpan step = TimeSpan.FromTicks(server.Lease.Ticks * 3 / 4);
            for (int round = 0; round < 4; round++)
            {
                server.Clock.Advance(step);
                Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.Renew(client.ClientId)).ConfigureAwait(false), "RENEW in round " + round);
            }

            COMPOUND4res read = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 0UL, 5U)).ConfigureAwait(false);
            Nfs40Check.Ok(read, "READ with the open stateid after three lease periods of renewal");
        }
    }
}
