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
    /// NFSv4.0 client records, leases and seqid replays: the SETCLIENTID and SETCLIENTID_CONFIRM case tables (RFC 7530
    /// 16.33.5 and 16.34.5), expired leases (9.6.3, 16.29.4), the open-owner seqid rules (9.1.7) and the duplicate request
    /// cache.
    /// </summary>
    internal static class Nfs40ClientIdentityComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("SetClientIdNewVerifier", "RFC 7530 16.33.5 and 16.34.5: a new verifier gets a new client ID and confirm verifier, a replaced unconfirmed record is NFS4ERR_STALE_CLIENTID, and confirming the new record purges the old client's state, whose stateids and client ID are then NFS4ERR_EXPIRED", Names("SETCLIENTID", "SETCLIENTID_CONFIRM", "CLOSE", "RENEW"), Names("SETCLIENTID_CONFIRM:NFS4ERR_STALE_CLIENTID", "RENEW:NFS4ERR_EXPIRED"), SetClientIdNewVerifierAsync),
                ServerRaw("SetClientIdOtherPrincipalWithoutState", "RFC 7530 9.1.2 and 16.33.5: SETCLIENTID of a confirmed client string by another principal succeeds while the client holds no state", Names("SETCLIENTID"), Names(), cancellationToken => WithServerAsync(SetClientIdOtherPrincipalWithoutStateAsync, cancellationToken)),
                Server("SeqidErrorsAndReplays", "RFC 7530 9.1.7: an OPEN error advances the open-owner seqid, and repeating the last OPEN, OPEN_CONFIRM or CLOSE of an owner with its seqid returns the stored reply", Names("OPEN", "OPEN_CONFIRM", "CLOSE"), Names("OPEN:NFS4ERR_NOENT", "OPEN:NFS4ERR_BAD_SEQID"), SeqidErrorsAndReplaysAsync),
                Server("DuplicateRequestCache", "RFC 7530 16.33.5: a retransmitted non-idempotent COMPOUND (same XID and arguments) is answered from the duplicate request cache", Names("CREATE"), Names("CREATE:NFS4ERR_EXIST"), DuplicateRequestCacheAsync),
            };
        }

        private static async Task SetClientIdNewVerifierAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            string identity = "onfs-comp-v40-reboot-" + Guid.NewGuid().ToString("N");
            ulong original = await client.EstablishAsync(identity, cancellationToken).ConfigureAwait(false);
            byte[] originalConfirm = client.Confirm;
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "reboot-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);

            COMPOUND4res first = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientId(identity, Encoding.ASCII.GetBytes("verf0002"))).ConfigureAwait(false);
            Nfs40Check.Ok(first, "SETCLIENTID with a new verifier");
            SETCLIENTID4resok unconfirmed = first.resarray![0].opsetclientid!.resok4!;
            Nfs40Check.That(unconfirmed.clientid!.Value != original, "A new verifier gets a new client ID (RFC 7530 16.33.5, CID4b).");
            Nfs40Check.That(!unconfirmed.setclientid_confirm!.Value.AsSpan().SequenceEqual(originalConfirm), "A new verifier gets a new confirm verifier.");

            COMPOUND4res second = await client.SendAsync(cancellationToken, Nfs40Ops.SetClientId(identity, Encoding.ASCII.GetBytes("verf0003"))).ConfigureAwait(false);
            Nfs40Check.Ok(second, "SETCLIENTID replacing the unconfirmed record");
            SETCLIENTID4resok replacement = second.resarray![0].opsetclientid!.resok4!;
            Nfs40Check.That(replacement.clientid!.Value != original && replacement.clientid.Value != unconfirmed.clientid.Value, "The replacing record has a client ID of its own (RFC 7530 16.33.5, CID4c).");
            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(unconfirmed.clientid.Value, unconfirmed.setclientid_confirm.Value!)).ConfigureAwait(false),
                nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                nfsstat4.NFS4ERR_STALE_CLIENTID,
                "SETCLIENTID_CONFIRM of the replaced unconfirmed record");

            COMPOUND4res read = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 0UL, 5U)).ConfigureAwait(false);
            Nfs40Check.Ok(read, "Before SETCLIENTID_CONFIRM the old client's state is intact (RFC 7530 16.33.5)");

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.SetClientIdConfirm(replacement.clientid.Value, replacement.setclientid_confirm!.Value!)).ConfigureAwait(false), "SETCLIENTID_CONFIRM of the new record");
            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(opened.StateId, opened.NextSeqid)).ConfigureAwait(false),
                nfs_opnum4.OP_CLOSE,
                nfsstat4.NFS4ERR_EXPIRED,
                "CLOSE with a stateid of the purged client (RFC 7530 16.34.5, CID1)");
            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.Renew(original)).ConfigureAwait(false),
                nfs_opnum4.OP_RENEW,
                nfsstat4.NFS4ERR_EXPIRED,
                "RENEW of the purged client ID");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.Renew(replacement.clientid.Value)).ConfigureAwait(false), "RENEW of the new client ID");
        }

        private static async Task SetClientIdOtherPrincipalWithoutStateAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            string identity = "onfs-comp-v40-shared-" + Guid.NewGuid().ToString("N");
            await using Nfs40ComplianceClient owner = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            owner.Uid = 1000U;
            owner.Gid = 1000U;
            _ = await owner.EstablishAsync(identity, cancellationToken).ConfigureAwait(false);

            await using Nfs40ComplianceClient other = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            other.Uid = 2000U;
            other.Gid = 2000U;
            Nfs40Check.Ok(
                await other.SendAsync(cancellationToken, Nfs40Ops.SetClientId(identity, Encoding.ASCII.GetBytes("verf0001"))).ConfigureAwait(false),
                "SETCLIENTID by another principal while the client string holds no state (RFC 7530 9.1.2, CID2)");
        }

        private static async Task SeqidErrorsAndReplaysAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res created = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Open(client.ClientId, "replay-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, "replayed.txt", true),
                Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(created, "OPEN4_CREATE");
            OPEN4resok openResult = created.resarray![1].opopen!.resok4!;
            byte[] handle = created.resarray[2].opgetfh!.resok4!.@object!.Value!;
            COMPOUND4res createdAgain = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Open(client.ClientId, "replay-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, "replayed.txt", true),
                Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(createdAgain, "A replayed OPEN returns the stored reply (RFC 7530 9.1.7, RPLY1)");
            Nfs40Check.That(createdAgain.resarray![1].opopen!.resok4!.stateid!.other.AsSpan().SequenceEqual(openResult.stateid!.other), "The replayed OPEN returns the same stateid.");
            Nfs40Check.That(createdAgain.resarray[2].opgetfh!.resok4!.@object!.Value.AsSpan().SequenceEqual(handle), "After a replayed OPEN the current filehandle is the opened file.");

            stateid4 stateId = openResult.stateid!;
            uint seqid = 1U;
            if ((openResult.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0U)
            {
                COMPOUND4res confirmed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(stateId, seqid)).ConfigureAwait(false);
                Nfs40Check.Ok(confirmed, "OPEN_CONFIRM");
                COMPOUND4res confirmedAgain = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(stateId, seqid)).ConfigureAwait(false);
                Nfs40Check.Ok(confirmedAgain, "A replayed OPEN_CONFIRM returns the stored reply (RPLY12)");
                stateId = confirmed.resarray![1].opopen_confirm!.resok4!.open_stateid!;
                seqid++;
            }

            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "replay-owner", seqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "missing.txt", false)).ConfigureAwait(false),
                nfs_opnum4.OP_OPEN,
                nfsstat4.NFS4ERR_NOENT,
                "OPEN of a missing file");
            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "replay-owner", seqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false),
                nfs_opnum4.OP_OPEN,
                nfsstat4.NFS4ERR_BAD_SEQID,
                "Another OPEN reusing the seqid of the failed OPEN, which advanced it (RFC 7530 9.1.7)");
            seqid++;

            COMPOUND4res closed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.Close(stateId, seqid)).ConfigureAwait(false);
            Nfs40Check.Ok(closed, "CLOSE with the seqid after the failed OPEN");
            COMPOUND4res closedAgain = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.Close(stateId, seqid)).ConfigureAwait(false);
            Nfs40Check.Ok(closedAgain, "A replayed CLOSE returns the stored reply (RPLY9)");
            Nfs40Check.That(closedAgain.resarray![1].opclose!.open_stateid!.seqid == closed.resarray![1].opclose!.open_stateid!.seqid, "The replayed CLOSE returns the same stateid.");
        }

        private static async Task DuplicateRequestCacheAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            uint xid = client.NextXid;
            COMPOUND4res created = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(nfs_ftype4.NF4DIR, "drc-directory", null)).ConfigureAwait(false);
            Nfs40Check.Ok(created, "CREATE of a directory");
            uint next = client.NextXid;
            client.NextXid = xid;
            COMPOUND4res retransmitted = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(nfs_ftype4.NF4DIR, "drc-directory", null)).ConfigureAwait(false);
            Nfs40Check.Ok(retransmitted, "The retransmitted CREATE is answered from the duplicate request cache (RPLY14)");
            client.NextXid = next;
            Nfs40Check.Fails(
                await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Create(nfs_ftype4.NF4DIR, "drc-directory", null)).ConfigureAwait(false),
                nfs_opnum4.OP_CREATE,
                nfsstat4.NFS4ERR_EXIST,
                "The same CREATE under a new XID");
        }
    }
}
