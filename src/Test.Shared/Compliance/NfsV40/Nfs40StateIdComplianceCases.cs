namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 stateid validation and share reservations on READ, WRITE, SETATTR, LOCK and OPEN_DOWNGRADE (RFC 7530
    /// Sections 9.1.4, 9.1.6, 9.1.7, 9.9 and 16.19).
    /// </summary>
    internal static class Nfs40StateIdComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("SpecialStateIdsAgainstDeny", "RFC 7530 9.1.4.3 and 9.1.6: with another open denying writes, WRITE and SETATTR size with the anonymous or READ bypass stateid are NFS4ERR_LOCKED; READ with the bypass stateid succeeds; any other all-zero or all-ones stateid is NFS4ERR_BAD_STATEID", Names("WRITE", "READ", "SETATTR"), Names("WRITE:NFS4ERR_LOCKED", "SETATTR:NFS4ERR_LOCKED", "READ:NFS4ERR_LOCKED", "READ:NFS4ERR_BAD_STATEID"), SpecialStateIdsAgainstDenyAsync),
                Server("OpenStateIdModes", "RFC 7530 9.1.6: SETATTR size with a read-only open stateid is NFS4ERR_OPENMODE and a stateid for another file is NFS4ERR_BAD_STATEID (9.1.4.4)", Names("SETATTR", "WRITE"), Names("SETATTR:NFS4ERR_OPENMODE", "WRITE:NFS4ERR_BAD_STATEID"), OpenStateIdModesAsync),
                Server("DowngradeToOpensInEffect", "RFC 7530 16.19.4: OPEN_DOWNGRADE to access and deny that no OPEN of the open-owner asked for is NFS4ERR_INVAL", Names("OPEN_DOWNGRADE"), Names("OPEN_DOWNGRADE:NFS4ERR_INVAL"), DowngradeToOpensInEffectAsync),
                Server("SameOwnerShareConflict", "RFC 7530 9.9: an OPEN that conflicts with a deny of the same open-owner is NFS4ERR_SHARE_DENIED", Names("OPEN"), Names("OPEN:NFS4ERR_SHARE_DENIED"), SameOwnerShareConflictAsync),
                Server("OldStateIdAdvancesSeqid", "RFC 7530 9.1.7: CLOSE with an old stateid is NFS4ERR_OLD_STATEID and the open-owner seqid advances", Names("CLOSE"), Names("CLOSE:NFS4ERR_OLD_STATEID"), OldStateIdAdvancesSeqidAsync),
                Server("ReadLockNeedsReadOpen", "RFC 7530 16.10.5: on a POSIX file system a READ_LT under an open for write only is NFS4ERR_OPENMODE", Names("LOCK"), Names("LOCK:NFS4ERR_OPENMODE"), ReadLockNeedsReadOpenAsync),
                Server("OwnerLocksMerge", "RFC 7530 16.11: after an owner extends its lock with an overlapping LOCK, LOCKT by another owner is NFS4ERR_DENIED with the merged range", Names("LOCK", "LOCKT"), Names("LOCKT:NFS4ERR_DENIED"), OwnerLocksMergeAsync),
                Server("GuardedRecreateIsExist", "RFC 7530 16.16.5: a GUARDED4 OPEN of a name that exists is NFS4ERR_EXIST even when the existing open's deny would refuse the access", Names("OPEN"), Names("OPEN:NFS4ERR_EXIST"), GuardedRecreateIsExistAsync),
            };
        }

        private static async Task SpecialStateIdsAgainstDenyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            byte[] data = Encoding.UTF8.GetBytes("X");
            Nfs40OpenedFile denier = await client.OpenAsync(string.Empty, "file.txt", "deny-writer", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyWrite, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.Write(Nfs40Ops.AnonymousStateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_LOCKED, "WRITE with the anonymous stateid against DENY_WRITE");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.Write(Nfs40Ops.BypassStateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_LOCKED, "WRITE with the READ bypass stateid against DENY_WRITE");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.SizeAttribute(0UL))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_LOCKED, "SETATTR size with the anonymous stateid against DENY_WRITE");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.Read(Nfs40Ops.BypassStateId, 0UL, 4U)).ConfigureAwait(false), "READ with the READ bypass stateid");
            stateid4 zeroOtherOneSeqid = new stateid4 { seqid = 1U, other = new byte[12] };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.Read(zeroOtherOneSeqid, 0UL, 4U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_BAD_STATEID, "READ with all-zero other and seqid 1");
            stateid4 onesOtherZeroSeqid = new stateid4 { seqid = 0U, other = new byte[] { 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255 } };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(denier.Handle), Nfs40Ops.Read(onesOtherZeroSeqid, 0UL, 4U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_BAD_STATEID, "READ with all-ones other and seqid 0");

            Nfs40OpenedFile readDenier = await client.OpenAsync(string.Empty, "other.txt", "deny-reader", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyBoth, true, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readDenier.Handle), Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 0UL, 4U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_LOCKED, "READ with the anonymous stateid against DENY_READ");
        }

        private static async Task OpenStateIdModesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            byte[] data = Encoding.UTF8.GetBytes("X");
            Nfs40OpenedFile reader = await client.OpenAsync(string.Empty, "file.txt", "modes-reader", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(reader.Handle), Nfs40Ops.SetAttr(reader.StateId, Nfs40Ops.SizeAttribute(0UL))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_OPENMODE, "SETATTR size with a read-only open");

            Nfs40OpenedFile writer = await client.OpenAsync(string.Empty, "second.txt", "modes-writer", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, true, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(reader.Handle), Nfs40Ops.Write(writer.StateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_BAD_STATEID, "WRITE with the open stateid of another file");

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(writer.Handle), Nfs40Ops.Write(writer.StateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), "WRITE with an open for writing");
        }

        private static async Task DowngradeToOpensInEffectAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "downgrade-subset", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to READ when only BOTH was opened");
            await client.ReopenAsync(opened, string.Empty, "file.txt", "downgrade-subset", Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to READ when BOTH and WRITE were opened");
            COMPOUND4res downgraded = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone)).ConfigureAwait(false);
            Nfs40Check.Ok(downgraded, "OPEN_DOWNGRADE to WRITE, which was opened");
        }

        private static async Task SameOwnerShareConflictAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "same-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyWrite, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "same-owner", opened.NextSeqid, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN for write by the open-owner that denies writes");
        }

        private static async Task OldStateIdAdvancesSeqidAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "old-seqid-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 first = opened.StateId;
            await client.ReopenAsync(opened, string.Empty, "file.txt", "old-seqid-owner", Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(first, opened.NextSeqid++)).ConfigureAwait(false), nfs_opnum4.OP_CLOSE, nfsstat4.NFS4ERR_OLD_STATEID, "CLOSE with the stateid before the second OPEN");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(opened.StateId, opened.NextSeqid)).ConfigureAwait(false), "CLOSE with the next seqid after NFS4ERR_OLD_STATEID");
        }

        private static async Task ReadLockNeedsReadOpenAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile writer = await client.OpenAsync(string.Empty, "file.txt", "write-only-locker", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(writer.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 5UL, writer.StateId, writer.NextSeqid++, client.ClientId, "write-only-lock", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_OPENMODE, "READ_LT under an open for WRITE only");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(writer.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 5UL, writer.StateId, writer.NextSeqid++, client.ClientId, "write-only-lock-2", 0U)).ConfigureAwait(false), "WRITE_LT under an open for WRITE with the next open-owner seqid");
        }

        private static async Task OwnerLocksMergeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "merge-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 25UL, 75UL, opened.StateId, opened.NextSeqid++, client.ClientId, "merge-locker", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK [25, 100)");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockExisting(nfs_lock_type4.WRITE_LT, 50UL, 75UL, lockState, 1U)).ConfigureAwait(false), "LOCK [50, 125) by the same owner");
            COMPOUND4res tested = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, ulong.MaxValue, client.ClientId, "merge-tester")).ConfigureAwait(false);
            LOCK4denied conflict = Nfs40Check.Fails(tested, nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_DENIED, "LOCKT of the whole file").oplockt!.denied!;
            Nfs40Check.That(conflict.offset!.Value == 25UL && conflict.length!.Value == 100UL, "LOCKT reports the merged range [25, 125), got offset " + conflict.offset.Value + " length " + conflict.length!.Value + ".");
        }

        private static async Task GuardedRecreateIsExistAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "guarded.txt", "guarded-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyWrite, true, cancellationToken).ConfigureAwait(false);
            openflag4 guarded = new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.GUARDED4, createattrs = Nfs40Ops.EmptyAttributes() } };
            open_claim4 claim = new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Nfs40Ops.Name("guarded.txt") };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "guarded-owner", opened.NextSeqid, Nfs40Ops.AccessBoth, Nfs40Ops.DenyWrite, guarded, claim)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_EXIST, "GUARDED4 OPEN of a file that exists");
        }
    }
}
