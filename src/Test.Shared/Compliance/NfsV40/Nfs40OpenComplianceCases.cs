namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 share state: OPEN, OPEN_CONFIRM, OPEN_DOWNGRADE and CLOSE (RFC 7530 Sections 16.16, 16.18, 16.19 and
    /// 16.2, with open-owner seqids in 9.1.7).
    /// </summary>
    internal static class Nfs40OpenComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("OpenCreatePositive", "RFC 7530 16.16: OPEN4_CREATE makes the file, returns a stateid, change_info, rflags (CONFIRM for a new owner, LOCKTYPE_POSIX) and no delegation; the current filehandle is the file", Names("OPEN", "OPEN_CONFIRM"), Names(), OpenCreatePositiveAsync),
                Server("OpenExistingAndGuarded", "RFC 7530 16.16: OPEN4_NOCREATE opens an existing file, UNCHECKED4 create of an existing file opens it, GUARDED4 is NFS4ERR_EXIST and EXCLUSIVE4 repeats with the same verifier", Names("OPEN"), Names("OPEN:NFS4ERR_EXIST"), OpenExistingAndGuardedAsync),
                Server("OpenErrors", "RFC 7530 16.16: OPEN errors NOENT, ISDIR, SYMLINK, NOTDIR, INVAL (share access 0), NOFILEHANDLE, STALE_CLIENTID, ROFS, NAMETOOLONG and NOTSUPP (CLAIM_DELEGATE_PREV)", Names("OPEN"), Names("OPEN:NFS4ERR_NOENT", "OPEN:NFS4ERR_ISDIR", "OPEN:NFS4ERR_SYMLINK", "OPEN:NFS4ERR_NOTDIR", "OPEN:NFS4ERR_INVAL", "OPEN:NFS4ERR_NOFILEHANDLE", "OPEN:NFS4ERR_STALE_CLIENTID", "OPEN:NFS4ERR_ROFS", "OPEN:NFS4ERR_NAMETOOLONG", "OPEN:NFS4ERR_NOTSUPP"), OpenErrorsAsync),
                Server("OpenShareDenied", "RFC 7530 9.9 and 16.16: an OPEN whose access conflicts with another owner's deny, or whose deny conflicts with another's access, is NFS4ERR_SHARE_DENIED", Names("OPEN"), Names("OPEN:NFS4ERR_SHARE_DENIED"), OpenShareDeniedAsync),
                ServerRaw("OpenSeqidRules", "RFC 7530 9.1.7: errors advance the open-owner seqid, a seqid that is neither the next one nor a replay is NFS4ERR_BAD_SEQID, and a replay of the last request returns its reply", Names("OPEN"), Names("OPEN:NFS4ERR_BAD_SEQID"), cancellationToken => WithServerAsync(OpenSeqidRulesAsync, cancellationToken)),
                Server("OpenConfirmErrors", "RFC 7530 16.18: OPEN_CONFIRM errors BAD_SEQID and BAD_STATEID", Names("OPEN_CONFIRM"), Names("OPEN_CONFIRM:NFS4ERR_BAD_SEQID", "OPEN_CONFIRM:NFS4ERR_BAD_STATEID"), OpenConfirmErrorsAsync),
                Server("OpenDowngradePositiveAndErrors", "RFC 7530 16.19: OPEN_DOWNGRADE to a subset returns a newer stateid; INVAL for access not held, BAD_STATEID and BAD_SEQID", Names("OPEN_DOWNGRADE"), Names("OPEN_DOWNGRADE:NFS4ERR_INVAL", "OPEN_DOWNGRADE:NFS4ERR_BAD_STATEID", "OPEN_DOWNGRADE:NFS4ERR_BAD_SEQID"), OpenDowngradeAsync),
                ServerRaw("OpenConfirmIsDir", "RFC 7530 16.18: OPEN_CONFIRM with a directory as the current filehandle is NFS4ERR_ISDIR", Names("OPEN_CONFIRM"), Names("OPEN_CONFIRM:NFS4ERR_ISDIR"), cancellationToken => WithServerAsync(OpenConfirmIsDirAsync, cancellationToken)),
                ServerRaw("OpenDowngradeOldStateId", "RFC 7530 9.1.4.2: OPEN_DOWNGRADE with an older stateid seqid is NFS4ERR_OLD_STATEID", Names("OPEN_DOWNGRADE"), Names("OPEN_DOWNGRADE:NFS4ERR_OLD_STATEID"), cancellationToken => WithServerAsync(OpenDowngradeOldStateIdAsync, cancellationToken)),
                ServerRaw("StateOperationsNeedFileHandle", "RFC 7530 16.2, 16.18 and 16.19: CLOSE, OPEN_CONFIRM and OPEN_DOWNGRADE without a current filehandle are NFS4ERR_NOFILEHANDLE, and a closed stateid is no longer valid", Names("CLOSE", "OPEN_CONFIRM", "OPEN_DOWNGRADE"), Names("CLOSE:NFS4ERR_NOFILEHANDLE", "OPEN_CONFIRM:NFS4ERR_NOFILEHANDLE", "OPEN_DOWNGRADE:NFS4ERR_NOFILEHANDLE"), cancellationToken => WithServerAsync(StateOperationsNeedFileHandleAsync, cancellationToken)),
                Server("ClosePositiveAndErrors", "RFC 7530 16.2: CLOSE releases the share reservation; BAD_STATEID, BAD_SEQID and LOCKS_HELD", Names("CLOSE"), Names("CLOSE:NFS4ERR_BAD_STATEID", "CLOSE:NFS4ERR_BAD_SEQID", "CLOSE:NFS4ERR_LOCKS_HELD"), CloseAsync),
            };
        }

        internal static stateid4 Bogus(byte fill)
        {
            return new stateid4 { seqid = 1U, other = new byte[] { fill, fill, fill, fill, fill, fill, fill, fill, fill, fill, fill, fill } };
        }

        /// <summary>
        /// A stateid of the current server instance that designates no state (RFC 7530 13.1.5.2, NFS4ERR_BAD_STATEID): the
        /// first four bytes of "other" are copied from <paramref name="issued"/>, because OpenNFS keeps the instance epoch
        /// there and a stateid with an earlier epoch is NFS4ERR_STALE_STATEID (13.1.5.6).
        /// </summary>
        internal static stateid4 Unissued(stateid4 issued, byte fill)
        {
            byte[] other = new byte[] { issued.other![0], issued.other[1], issued.other[2], issued.other[3], fill, fill, fill, fill, fill, fill, fill, fill };
            return new stateid4 { seqid = 1U, other = other };
        }

        private static async Task OpenCreatePositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res opened = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Open(client.ClientId, "create-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, "created.txt", true),
                Nfs40Ops.GetFh(),
                Nfs40Ops.GetAttr(1, 4)).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "OPEN4_CREATE");
            OPEN4resok resok = opened.resarray![1].opopen!.resok4!;
            Nfs40Check.That(resok.stateid?.other?.Length == 12, "OPEN returns a stateid with a 12-byte other.");
            Nfs40NamespaceComplianceCases.CheckChangeInfo(resok.cinfo, "OPEN4_CREATE");
            Nfs40Check.That((resok.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0U, "The first OPEN of a new open-owner asks for OPEN_CONFIRM (RFC 7530 16.18.4).");
            Nfs40Check.That((resok.rflags & (uint)Nfs40Constants.OPEN4_RESULT_LOCKTYPE_POSIX) != 0U, "rflags has OPEN4_RESULT_LOCKTYPE_POSIX: byte-range locks follow POSIX semantics.");
            Nfs40Check.That(resok.delegation?.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "No delegation without a delegation host.");
            Nfs40Check.That(resok.attrset is not null, "OPEN returns attrset.");
            Nfs40AttributeValues attributes = Nfs40AttributeValues.Decode(opened.resarray[3].opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(attributes.Number(1) == (ulong)nfs_ftype4.NF4REG && attributes.Number(4) == 0UL, "The current filehandle is the new empty file.");
            Nfs40Check.That(File.Exists(server.HostPath("created.txt")), "The file exists on the host.");

            byte[] handle = opened.resarray[2].opgetfh!.resok4!.@object!.Value!;
            COMPOUND4res confirmed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(resok.stateid!, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(confirmed, "OPEN_CONFIRM");
            stateid4 confirmedState = confirmed.resarray![1].opopen_confirm!.resok4!.open_stateid!;
            Nfs40Check.That(confirmedState.other.AsSpan().SequenceEqual(resok.stateid!.other) && confirmedState.seqid == resok.stateid.seqid + 1U, "OPEN_CONFIRM returns the same stateid with the next seqid (RFC 7530 9.1.4.2).");

            COMPOUND4res second = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "create-owner", 2U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(second, "A second OPEN by the confirmed owner");
        }

        private static async Task OpenExistingAndGuardedAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile existing = await client.OpenAsync(string.Empty, "file.txt", "existing-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(existing.OpenResult.cinfo is not null, "OPEN4_NOCREATE returns change_info.");
            uint seqid = existing.NextSeqid;
            COMPOUND4res unchecked4 = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "existing-owner", seqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", true), Nfs40Ops.GetAttr(4)).ConfigureAwait(false);
            Nfs40Check.Ok(unchecked4, "UNCHECKED4 create of an existing file");
            Nfs40Check.That(Nfs40AttributeValues.Decode(unchecked4.resarray![2].opgetattr!.resok4!.obj_attributes!).Number(4) == (ulong)Nfs40ComplianceServer.FileContent.Length, "UNCHECKED4 leaves the existing file's data.");

            openflag4 guarded = new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.GUARDED4, createattrs = Nfs40Ops.EmptyAttributes() } };
            open_claim4 nullClaim = new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Nfs40Ops.Name("file.txt") };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "guarded-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, guarded, nullClaim)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_EXIST, "GUARDED4 create of an existing file");

            openflag4 exclusive = new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.EXCLUSIVE4, createverf = new verifier4 { Value = Encoding.ASCII.GetBytes("exclusiv") } } };
            open_claim4 exclusiveClaim = new open_claim4 { claim = open_claim_type4.CLAIM_NULL, file = Nfs40Ops.Name("exclusive.txt") };
            COMPOUND4res first = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "existing-owner", seqid++, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, exclusive, exclusiveClaim)).ConfigureAwait(false);
            Nfs40Check.Ok(first, "EXCLUSIVE4 create");
            uint[] attrset = Nfs40Check.Last(first).opopen!.resok4!.attrset!.Value!;
            Nfs40Check.That(
                attrset.Length > 1 && (attrset[1] & (1U << (int)(Nfs40Constants.FATTR4_TIME_ACCESS_SET - 32))) != 0 && (attrset[1] & (1U << (int)(Nfs40Constants.FATTR4_TIME_MODIFY_SET - 32))) != 0,
                "RFC 7530 16.16.5: the EXCLUSIVE4 attrset names the attributes that hold the verifier (time_access_set and time_modify_set).");
            COMPOUND4res retry = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "existing-owner", seqid++, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, exclusive, exclusiveClaim)).ConfigureAwait(false);
            Nfs40Check.Ok(retry, "EXCLUSIVE4 retry with the same verifier succeeds (RFC 7530 16.16.5)");
            openflag4 otherVerifier = new openflag4 { opentype = opentype4.OPEN4_CREATE, how = new createhow4 { mode = createmode4.EXCLUSIVE4, createverf = new verifier4 { Value = Encoding.ASCII.GetBytes("another!") } } };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "exclusive-other-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, otherVerifier, exclusiveClaim)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_EXIST, "EXCLUSIVE4 with another verifier");
        }

        private static async Task OpenErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            // A fresh open-owner per request keeps each check independent of open-owner seqid handling (RFC 7530 9.1.7).
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "errors-owner-1", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "missing.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOENT, "OPEN4_NOCREATE of a missing file");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "errors-owner-2", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "sub", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_ISDIR, "OPEN of a directory");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "file.txt")).ConfigureAwait(false), "CREATE symlink");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "errors-owner-3", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "lnk", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_SYMLINK, "OPEN of a symbolic link");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup("file.txt"), Nfs40Ops.Open(client.ClientId, "errors-owner-4", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "x", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOTDIR, "OPEN with a file as the current filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "errors-owner-5", 0U, 0U, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_INVAL, "OPEN with share_access 0 (RFC 7530 16.16.5)");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "errors-owner-6", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, new string('n', 300), true)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NAMETOOLONG, "OPEN4_CREATE of a 300-byte name");
            open_claim4 delegatePrevious = new open_claim4 { claim = open_claim_type4.CLAIM_DELEGATE_PREV, file_delegate_prev = Nfs40Ops.Name("file.txt") };
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.OpenWith(client.ClientId, "errors-owner-claim", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, new openflag4 { opentype = opentype4.OPEN4_NOCREATE }, delegatePrevious)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOTSUPP, "OPEN CLAIM_DELEGATE_PREV, which goes with the declined DELEGPURGE (RFC 7530 16.5.4)");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.Open(client.ClientId, "errors-owner-7", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, "readme.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_ROFS, "OPEN for write in a read-only export");
            COMPOUND4res readOnlyRead = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.Open(client.ClientId, "errors-owner-8", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "readme.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(readOnlyRead, "OPEN for read in a read-only export");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Open(client.ClientId, "errors-owner-9", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOFILEHANDLE, "OPEN without a filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(0x0BADC0DEUL, "stranger", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_STALE_CLIENTID, "OPEN with an unknown client ID");
        }

        private static async Task OpenShareDeniedAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            _ = await client.OpenAsync(string.Empty, "file.txt", "deny-write-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyWrite, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "writer-owner", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN for write against another owner's DENY_WRITE");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "reader-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), "OPEN for read alongside DENY_WRITE");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "deny-read-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyBoth, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN with DENY_BOTH while another owner reads");
        }

        private static async Task OpenSeqidRulesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "seqid-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            uint next = opened.NextSeqid;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "seqid-owner", next + 5U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BAD_SEQID, "OPEN with a seqid ahead of the next one");
            COMPOUND4res request = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "seqid-owner", next, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(request, "OPEN with the next seqid");
            COMPOUND4res replay = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "seqid-owner", next, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(replay, "A replay of the last OPEN returns its cached reply (RFC 7530 9.1.9)");
            stateid4 first = request.resarray![1].opopen!.resok4!.stateid!;
            stateid4 replayed = replay.resarray![1].opopen!.resok4!.stateid!;
            Nfs40Check.That(first.seqid == replayed.seqid && first.other.AsSpan().SequenceEqual(replayed.other), "The replayed OPEN returns the same stateid.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "seqid-owner", next - 2U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BAD_SEQID, "OPEN with an old seqid that is not the last one");
        }

        private static async Task OpenConfirmErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res opened = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "confirm-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "OPEN");
            stateid4 stateId = opened.resarray![1].opopen!.resok4!.stateid!;
            byte[] handle = opened.resarray[2].opgetfh!.resok4!.@object!.Value!;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(stateId, 7U)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_CONFIRM, nfsstat4.NFS4ERR_BAD_SEQID, "OPEN_CONFIRM with a wrong seqid");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(Unissued(stateId, 3), 1U)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_CONFIRM, nfsstat4.NFS4ERR_BAD_STATEID, "OPEN_CONFIRM of a stateid the server never issued");
        }

        private static async Task OpenDowngradeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "downgrade-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyWrite, false, cancellationToken).ConfigureAwait(false);
            await client.ReopenAsync(opened, string.Empty, "file.txt", "downgrade-owner", Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            COMPOUND4res downgraded = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false);
            Nfs40Check.Ok(downgraded, "OPEN_DOWNGRADE to READ, DENY_NONE");
            stateid4 newer = downgraded.resarray![1].opopen_downgrade!.resok4!.open_stateid!;
            Nfs40Check.That(newer.other.AsSpan().SequenceEqual(opened.StateId.other) && newer.seqid == opened.StateId.seqid + 1U, "OPEN_DOWNGRADE returns the stateid with the next seqid.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "other-writer", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), "Another owner may write once DENY_WRITE is gone");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(newer, opened.NextSeqid++, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to access the open does not hold");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(Unissued(newer, 4), opened.NextSeqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_BAD_STATEID, "OPEN_DOWNGRADE of a stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(newer, opened.NextSeqid + 9U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_BAD_SEQID, "OPEN_DOWNGRADE with a wrong seqid");
        }

        private static async Task OpenConfirmIsDirAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res opened = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "confirm-dir-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "OPEN");
            stateid4 stateId = opened.resarray![1].opopen!.resok4!.stateid!;
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.OpenConfirm(stateId, 1U)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_CONFIRM, nfsstat4.NFS4ERR_ISDIR, "OPEN_CONFIRM with a directory as the current filehandle");
        }

        private static async Task OpenDowngradeOldStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "old-downgrade-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            await client.ReopenAsync(opened, string.Empty, "file.txt", "old-downgrade-owner", Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), "OPEN_DOWNGRADE");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_OLD_STATEID, "OPEN_DOWNGRADE with the stateid before the last downgrade");
        }

        private static async Task StateOperationsNeedFileHandleAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res opened = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "no-handle-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, "file.txt", false), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "OPEN");
            stateid4 stateId = opened.resarray![1].opopen!.resok4!.stateid!;
            byte[] handle = opened.resarray[2].opgetfh!.resok4!.@object!.Value!;

            // RFC 7530 9.1.7: NFS4ERR_NOFILEHANDLE is one of the errors after which the open-owner seqid stays where it is.
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.OpenConfirm(stateId, 1U)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_CONFIRM, nfsstat4.NFS4ERR_NOFILEHANDLE, "OPEN_CONFIRM without a filehandle");
            COMPOUND4res confirmed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.OpenConfirm(stateId, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(confirmed, "OPEN_CONFIRM with the file as the current filehandle");
            stateid4 confirmedState = confirmed.resarray![1].opopen_confirm!.resok4!.open_stateid!;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.OpenDowngrade(confirmedState, 2U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone)).ConfigureAwait(false), nfs_opnum4.OP_OPEN_DOWNGRADE, nfsstat4.NFS4ERR_NOFILEHANDLE, "OPEN_DOWNGRADE without a filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Close(confirmedState, 2U)).ConfigureAwait(false), nfs_opnum4.OP_CLOSE, nfsstat4.NFS4ERR_NOFILEHANDLE, "CLOSE without a filehandle");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.Close(confirmedState, 2U)).ConfigureAwait(false), "CLOSE");
            nfsstat4 afterStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.Read(confirmedState, 0UL, 4U)).ConfigureAwait(false)));
            Nfs40Check.That(afterStatus == nfsstat4.NFS4ERR_BAD_STATEID || afterStatus == nfsstat4.NFS4ERR_OLD_STATEID, "The closed stateid is no longer valid, got " + afterStatus + ".");
        }

        private static async Task CloseAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "close-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyWrite, false, cancellationToken).ConfigureAwait(false);
            await client.ReopenAsync(opened, string.Empty, "file.txt", "close-owner", Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 10UL, opened.StateId, opened.NextSeqid++, client.ClientId, "close-lock-owner", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(opened.StateId, opened.NextSeqid++)).ConfigureAwait(false), nfs_opnum4.OP_CLOSE, nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE while the open's lock-owner holds a lock");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 10UL, lockState, 1U)).ConfigureAwait(false), "LOCKU");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(Unissued(opened.StateId, 6), opened.NextSeqid)).ConfigureAwait(false), nfs_opnum4.OP_CLOSE, nfsstat4.NFS4ERR_BAD_STATEID, "CLOSE of a stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(opened.StateId, opened.NextSeqid + 9U)).ConfigureAwait(false), nfs_opnum4.OP_CLOSE, nfsstat4.NFS4ERR_BAD_SEQID, "CLOSE with a wrong seqid");

            COMPOUND4res downgrade = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false);
            Nfs40Check.Ok(downgrade, "OPEN_DOWNGRADE");
            stateid4 current = downgrade.resarray![1].opopen_downgrade!.resok4!.open_stateid!;

            COMPOUND4res closed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(current, opened.NextSeqid++)).ConfigureAwait(false);
            Nfs40Check.Ok(closed, "CLOSE");
            Nfs40Check.That(closed.resarray![1].opclose!.open_stateid is not null, "CLOSE returns a stateid.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(client.ClientId, "writer-after-close", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false), "CLOSE released the deny");
        }
    }
}
