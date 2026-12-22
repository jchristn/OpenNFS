namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 compliance cases for the open, lock and stateid operations (RFC 8881 Sections 8, 9, 18.2, 18.6, 18.10
    /// to 18.12, 18.16, 18.18, 18.38, 18.48): every reply field on success and each listed error the server can be
    /// driven to return.
    /// </summary>
    internal static class NfsV41StateComplianceCases
    {
        private const uint ResultConfirm = (uint)Nfs41Constants.OPEN4_RESULT_CONFIRM;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Op.OPEN.Create", "RFC 8881 18.16.3: OPEN with create returns a stateid with seqid 1, change_info4 of the directory, no OPEN4_RESULT_CONFIRM, attrset and a delegation result; a second OPEN by the same owner advances the same stateid; EXCLUSIVE4_1 with the same verifier succeeds again", "OPEN", null, OpenCreateAsync),
                Case("Op.OPEN.Errors", "RFC 8881 18.16.3: GUARDED4 of an existing file or EXCLUSIVE4_1 with another verifier is NFS4ERR_EXIST, NOCREATE of a missing name NFS4ERR_NOENT, a directory NFS4ERR_ISDIR, a symbolic link NFS4ERR_SYMLINK, a file as directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL, a name over the maximum NFS4ERR_NAMETOOLONG, a conflicting deny NFS4ERR_SHARE_DENIED, a create on a read-only export NFS4ERR_ROFS", "OPEN", new[] { "NFS4ERR_EXIST", "NFS4ERR_NOENT", "NFS4ERR_ISDIR", "NFS4ERR_SYMLINK", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL", "NFS4ERR_NAMETOOLONG", "NFS4ERR_SHARE_DENIED", "NFS4ERR_ROFS" }, OpenErrorsAsync),
                Case("Op.OPEN_DOWNGRADE", "RFC 8881 18.18.3: OPEN_DOWNGRADE to a subset of the opens advances the stateid and narrows access; an access not held is NFS4ERR_INVAL, an unknown stateid NFS4ERR_BAD_STATEID, a superseded stateid NFS4ERR_OLD_STATEID", "OPEN_DOWNGRADE", new[] { "NFS4ERR_INVAL", "NFS4ERR_BAD_STATEID", "NFS4ERR_OLD_STATEID" }, OpenDowngradeAsync),
                Case("Op.CLOSE", "RFC 8881 18.2.3: CLOSE ends the open and its stateid is NFS4ERR_BAD_STATEID afterwards; with byte-range locks held it is NFS4ERR_LOCKS_HELD; a superseded stateid is NFS4ERR_OLD_STATEID", "CLOSE", new[] { "NFS4ERR_BAD_STATEID", "NFS4ERR_LOCKS_HELD", "NFS4ERR_OLD_STATEID" }, CloseAsync),
                Case("Op.LOCK", "RFC 8881 18.10.3: LOCK by a new lock-owner returns a lock stateid distinct from the open stateid with seqid 1, a second LOCK advances it; a conflict is NFS4ERR_DENIED with the conflicting range, type and owner; length 0 or a range past the maximum offset NFS4ERR_INVAL; an unknown open stateid NFS4ERR_BAD_STATEID", "LOCK", new[] { "NFS4ERR_DENIED", "NFS4ERR_INVAL", "NFS4ERR_BAD_STATEID" }, LockAsync),
                Case("Op.LOCKT", "RFC 8881 18.11.3: LOCKT without a conflict is NFS4_OK; with one NFS4ERR_DENIED with the conflicting lock; length 0 NFS4ERR_INVAL", "LOCKT", new[] { "NFS4ERR_DENIED", "NFS4ERR_INVAL" }, LockTestAsync),
                Case("Op.LOCKU", "RFC 8881 18.12.3: LOCKU advances the lock stateid and frees the range for others; an unknown stateid is NFS4ERR_BAD_STATEID, length 0 NFS4ERR_INVAL", "LOCKU", new[] { "NFS4ERR_BAD_STATEID", "NFS4ERR_INVAL" }, UnlockAsync),
                Case("Op.TEST_STATEID", "RFC 8881 18.48.3: TEST_STATEID returns one status per stateid: NFS4_OK for a valid stateid whatever its seqid, NFS4ERR_BAD_STATEID for an unknown one", "TEST_STATEID", null, TestStateIdAsync),
                Case("Op.FREE_STATEID", "RFC 8881 18.38.3: FREE_STATEID of a lock stateid with locks is NFS4ERR_LOCKS_HELD; after LOCKU it succeeds and TEST_STATEID reports the stateid unknown; an unknown stateid is NFS4ERR_BAD_STATEID", "FREE_STATEID", new[] { "NFS4ERR_LOCKS_HELD", "NFS4ERR_BAD_STATEID" }, FreeStateIdAsync),
                Case("Op.DELEGRETURN", "RFC 8881 18.6.3: DELEGRETURN of a stateid that is not a delegation is NFS4ERR_BAD_STATEID", "DELEGRETURN", new[] { "NFS4ERR_BAD_STATEID" }, DelegReturnAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string entry, string[]? errors, Func<CancellationToken, Task> body)
        {
            List<string> tags = new List<string>();
            if (errors is not null)
            {
                for (int index = 0; index < errors.Length; index++)
                {
                    tags.Add(entry + ":" + errors[index]);
                }
            }

            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, new[] { entry }, body, tags);
        }

        private static async Task OpenCreateAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            byte[] owner = harness.NextOwner();
            COMPOUND4res created = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("new.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, owner, true, createmode4.GUARDED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "OPEN GUARDED4 new.txt");
            OPEN4resok resok = created.resarray![2].opopen!.resok4!;
            Nfs41WireAssert.True(resok.stateid?.other is { Length: 12 } && resok.stateid.seqid == 1U, "The first open stateid has seqid 1 (8.2.2).");
            NfsV41ComplianceChecks.Changed(resok.cinfo, "OPEN create");
            Nfs41WireAssert.True((resok.rflags & ResultConfirm) == 0U, "OPEN4_RESULT_CONFIRM MUST NOT be set in NFSv4.1 (18.16.3).");
            Nfs41WireAssert.True(resok.attrset?.Value is not null, "attrset is returned.");
            Nfs41WireAssert.True(resok.delegation?.delegation_type is not null, "A delegation result is returned.");
            Nfs41WireAssert.True(System.IO.File.Exists(harness.Server.ExportPath("new.txt")), "The file exists on the host.");

            COMPOUND4res upgrade = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("new.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, owner, false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Final(upgrade, nfsstat4.NFS4_OK, "second OPEN by the same owner");
            NfsV41ComplianceChecks.Advanced(upgrade.resarray![2].opopen!.resok4!.stateid, resok.stateid!, "OPEN upgrade");
            Nfs41WireAssert.True(upgrade.resarray[2].opopen!.resok4!.cinfo is not null, "cinfo is returned without create too.");

            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            nfs_argop4 exclusive = Nfs41WireOps.Open("excl.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), true, createmode4.EXCLUSIVE4_1, verifier);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), exclusive).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN EXCLUSIVE4_1");
            nfs_argop4 retry = Nfs41WireOps.Open("excl.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), true, createmode4.EXCLUSIVE4_1, verifier);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), retry).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN EXCLUSIVE4_1 retry with the same verifier (18.16.3)");
        }

        private static async Task OpenErrorsAsync(CancellationToken cancellationToken)
        {
            await using (NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                harness.WriteHostFile("exists.txt", "e");
                harness.MakeHostDirectory("adir");
                byte[] file = await harness.HandleOfAsync("exists.txt", cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await Open(harness, "exists.txt", true, createmode4.GUARDED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "OPEN GUARDED4 of an existing file");
                Nfs41WireAssert.Final(await Open(harness, "excl.txt", true, createmode4.EXCLUSIVE4_1, new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN EXCLUSIVE4_1");
                Nfs41WireAssert.Final(await Open(harness, "excl.txt", true, createmode4.EXCLUSIVE4_1, new byte[] { 2, 2, 2, 2, 2, 2, 2, 2 }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "OPEN EXCLUSIVE4_1 with another verifier");
                Nfs41WireAssert.Final(await Open(harness, "absent.txt", false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "OPEN NOCREATE of a missing name");
                Nfs41WireAssert.Final(await Open(harness, "adir", false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "OPEN of a directory");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("sl", "exists.txt")).ConfigureAwait(false), nfsstat4.NFS4_OK, "CREATE symbolic link");
                Nfs41WireAssert.Final(await Open(harness, "sl", false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_SYMLINK, "OPEN of a symbolic link (18.16.3)");
                Nfs41WireAssert.Final(
                    await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Open("x", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), false, createmode4.UNCHECKED4, null)).ConfigureAwait(false),
                    nfsstat4.NFS4ERR_NOTDIR,
                    "OPEN in a regular file");
                nfs_argop4 empty = Nfs41WireOps.Open("x", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), true, createmode4.UNCHECKED4, null);
                empty.opopen!.claim!.file = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), empty).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "OPEN of a zero-length name");
                Nfs41WireAssert.Final(await Open(harness, NfsV41ComplianceChecks.LongName(300), true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NAMETOOLONG, "OPEN of a 300-byte name");
                _ = await harness.OpenFileAsync("exists.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite, harness.NextOwner(), cancellationToken).ConfigureAwait(false);
                COMPOUND4res denied = await harness.SendAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Open("exists.txt", Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
                Nfs41WireAssert.Final(denied, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN for WRITE against another owner's DENY_WRITE (9.7)");
                nfs_argop4 badAccess = Nfs41WireOps.Open("exists.txt", 0U, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), false, createmode4.UNCHECKED4, null);
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), badAccess).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "OPEN with share_access 0 (18.16.3)");
            }

            await using (NfsV41ComplianceHarness readOnly = await NfsV41ComplianceHarness.StartAsync(cancellationToken, readOnly: true).ConfigureAwait(false))
            {
                Nfs41WireAssert.Final(await Open(readOnly, "ro.txt", true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "OPEN create on a read-only export");
            }
        }

        private static Task<COMPOUND4res> Open(NfsV41ComplianceHarness harness, string name, bool create, createmode4 mode, byte[]? verifier, CancellationToken cancellationToken)
        {
            return harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), create, mode, verifier));
        }

        private static async Task OpenDowngradeAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            byte[] owner = harness.NextOwner();
            _ = await harness.OpenFileAsync("d.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("d.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            COMPOUND4res downgraded = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.OpenDowngrade(file.OpenStateId, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false);
            Nfs41WireAssert.Final(downgraded, nfsstat4.NFS4_OK, "OPEN_DOWNGRADE to READ");
            stateid4 next = downgraded.resarray![2].opopen_downgrade!.resok4!.open_stateid!;
            NfsV41ComplianceChecks.Advanced(next, file.OpenStateId, "OPEN_DOWNGRADE");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(next, 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_OPENMODE, "WRITE after the downgrade to READ");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.OpenDowngrade(next, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to WRITE, not held any more");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.OpenDowngrade(NfsV41ComplianceChecks.Bogus(), Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "OPEN_DOWNGRADE of an unknown stateid");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.OpenDowngrade(file.OpenStateId, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false), nfsstat4.NFS4ERR_OLD_STATEID, "OPEN_DOWNGRADE with a superseded stateid");
        }

        private static async Task CloseAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("c.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Close(file.OpenStateId)).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLOSE");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.OpenStateId, 0, 1)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "READ with a closed stateid");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Close(file.OpenStateId)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "CLOSE of a closed stateid");

            NfsV41ComplianceFile locked = await harness.OpenFileAsync("l.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res lockResult = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(locked.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, locked.OpenStateId, Encoding.ASCII.GetBytes("close-lock"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(lockResult, nfsstat4.NFS4_OK, "LOCK");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(locked.Handle), Nfs41WireOps.Close(locked.OpenStateId)).ConfigureAwait(false), nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE with a byte-range lock held (18.2.3)");

            byte[] owner = harness.NextOwner();
            NfsV41ComplianceFile first = await harness.OpenFileAsync("o.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            _ = await harness.OpenFileAsync("o.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(first.Handle), Nfs41WireOps.Close(first.OpenStateId)).ConfigureAwait(false), nfsstat4.NFS4ERR_OLD_STATEID, "CLOSE with the stateid the second OPEN superseded");
        }

        private static async Task<stateid4> LockAsync(NfsV41ComplianceHarness harness, NfsV41ComplianceFile file, string owner, ulong offset, ulong length, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, offset, length, file.OpenStateId, Encoding.ASCII.GetBytes(owner))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "LOCK by " + owner);
            return result.resarray![2].oplock!.resok4!.lock_stateid!;
        }

        private static async Task LockAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("k.txt", cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile other = await harness.OpenFileAsync("k.txt", cancellationToken).ConfigureAwait(false);
            stateid4 lockState = await LockAsync(harness, file, "locker-a", 0, 100, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(lockState.seqid == 1U && lockState.other is { Length: 12 }, "A new lock stateid has seqid 1.");
            Nfs41WireAssert.True(!lockState.other!.AsSpan().SequenceEqual(file.OpenStateId.other), "The lock stateid differs from the open stateid (8.2.2).");
            COMPOUND4res more = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 200, 10, lockState)).ConfigureAwait(false);
            Nfs41WireAssert.Final(more, nfsstat4.NFS4_OK, "LOCK by the existing lock-owner");
            NfsV41ComplianceChecks.Advanced(more.resarray![2].oplock!.resok4!.lock_stateid, lockState, "LOCK existing owner");

            COMPOUND4res conflict = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(other.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.READ_LT, 50, 10, other.OpenStateId, Encoding.ASCII.GetBytes("locker-b"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(conflict, nfsstat4.NFS4ERR_DENIED, "LOCK over another owner's write lock");
            LOCK4denied denied = conflict.resarray![2].oplock!.denied!;
            Nfs41WireAssert.True(denied.locktype == nfs_lock_type4.WRITE_LT, "LOCK4denied reports the conflicting lock type.");
            Nfs41WireAssert.True(denied.offset!.Value <= 50UL && denied.offset.Value + denied.length!.Value >= 60UL, "LOCK4denied covers the requested range (18.10.3).");
            Nfs41WireAssert.True(Encoding.ASCII.GetString(denied.owner!.Value!.owner!) == "locker-a", "LOCK4denied names the conflicting owner.");

            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(other.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 500, 0, other.OpenStateId, Encoding.ASCII.GetBytes("locker-c"))).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOCK of length 0");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(other.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, ulong.MaxValue - 5UL, 10, other.OpenStateId, Encoding.ASCII.GetBytes("locker-d"))).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOCK whose range passes the maximum offset");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(other.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 1000, 10, NfsV41ComplianceChecks.Bogus(), Encoding.ASCII.GetBytes("locker-e"))).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "LOCK with an unknown open stateid");
        }

        private static async Task LockTestAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("t.txt", cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(harness, file, "holder", 10, 10, cancellationToken).ConfigureAwait(false);
            ulong clientId = harness.Client.ClientId;
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 100, 10, clientId, Encoding.ASCII.GetBytes("tester"))).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCKT of a free range");
            COMPOUND4res denied = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockTest(nfs_lock_type4.READ_LT, 15, 1, clientId, Encoding.ASCII.GetBytes("tester"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(denied, nfsstat4.NFS4ERR_DENIED, "LOCKT over the holder's lock");
            LOCK4denied conflict = denied.resarray![2].oplockt!.denied!;
            Nfs41WireAssert.True(conflict.offset!.Value == 10UL && conflict.length!.Value == 10UL && conflict.locktype == nfs_lock_type4.WRITE_LT, "LOCK4denied reports the conflicting lock range and type.");
            Nfs41WireAssert.True(Encoding.ASCII.GetString(conflict.owner!.Value!.owner!) == "holder", "LOCK4denied names the holder.");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockTest(nfs_lock_type4.READ_LT, 0, 0, clientId, Encoding.ASCII.GetBytes("tester"))).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOCKT of length 0");
            COMPOUND4res own = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 10, 10, clientId, Encoding.ASCII.GetBytes("holder"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(own, nfsstat4.NFS4_OK, "LOCKT by the holder itself (18.11.3: the owner's own locks do not conflict)");
        }

        private static async Task UnlockAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("u.txt", cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile other = await harness.OpenFileAsync("u.txt", cancellationToken).ConfigureAwait(false);
            stateid4 lockState = await LockAsync(harness, file, "unlocker", 0, 10, cancellationToken).ConfigureAwait(false);
            COMPOUND4res unlocked = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 10, lockState)).ConfigureAwait(false);
            Nfs41WireAssert.Final(unlocked, nfsstat4.NFS4_OK, "LOCKU");
            NfsV41ComplianceChecks.Advanced(unlocked.resarray![2].oplocku!.lock_stateid, lockState, "LOCKU");
            _ = await LockAsync(harness, other, "after-unlock", 0, 10, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 10, NfsV41ComplianceChecks.Bogus())).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "LOCKU of an unknown stateid");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 0, unlocked.resarray[2].oplocku!.lock_stateid!)).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOCKU of length 0");
        }

        private static async Task TestStateIdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("ts.txt", cancellationToken).ConfigureAwait(false);
            stateid4 seqidZero = Nfs41WireOps.StateId(0U, file.OpenStateId.other!);
            COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.TestStateIds(file.OpenStateId, NfsV41ComplianceChecks.Bogus(), seqidZero)).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "TEST_STATEID");
            nfsstat4[] codes = result.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes!;
            Nfs41WireAssert.True(codes.Length == 3, "One status per stateid.");
            Nfs41WireAssert.True(codes[0] == nfsstat4.NFS4_OK, "A valid open stateid is NFS4_OK.");
            Nfs41WireAssert.True(codes[1] == nfsstat4.NFS4ERR_BAD_STATEID, "An unknown stateid is NFS4ERR_BAD_STATEID, got " + codes[1] + ".");
            Nfs41WireAssert.True(codes[2] == nfsstat4.NFS4_OK, "TEST_STATEID ignores the seqid (18.48.3), got " + codes[2] + ".");
            COMPOUND4res none = await harness.SendAsync(cancellationToken, Nfs41WireOps.TestStateIds()).ConfigureAwait(false);
            Nfs41WireAssert.Final(none, nfsstat4.NFS4_OK, "TEST_STATEID of no stateids");
            Nfs41WireAssert.True(none.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes!.Length == 0, "No stateids, no statuses.");
        }

        private static async Task FreeStateIdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("fs.txt", cancellationToken).ConfigureAwait(false);
            stateid4 lockState = await LockAsync(harness, file, "freer", 0, 10, cancellationToken).ConfigureAwait(false);
            COMPOUND4res held = await harness.SendAsync(cancellationToken, Nfs41WireOps.FreeStateId(lockState)).ConfigureAwait(false);
            Nfs41WireAssert.Final(held, nfsstat4.NFS4ERR_LOCKS_HELD, "FREE_STATEID of a lock stateid with locks");
            COMPOUND4res unlocked = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 10, lockState)).ConfigureAwait(false);
            Nfs41WireAssert.Final(unlocked, nfsstat4.NFS4_OK, "LOCKU");
            stateid4 current = unlocked.resarray![2].oplocku!.lock_stateid!;
            COMPOUND4res freed = await harness.SendAsync(cancellationToken, Nfs41WireOps.FreeStateId(current)).ConfigureAwait(false);
            Nfs41WireAssert.Final(freed, nfsstat4.NFS4_OK, "FREE_STATEID after LOCKU");
            Nfs41WireAssert.True(freed.resarray![1].opfree_stateid!.fsr_status == nfsstat4.NFS4_OK, "fsr_status is NFS4_OK.");
            COMPOUND4res tested = await harness.SendAsync(cancellationToken, Nfs41WireOps.TestStateIds(current)).ConfigureAwait(false);
            Nfs41WireAssert.True(tested.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes![0] == nfsstat4.NFS4ERR_BAD_STATEID, "A freed stateid is unknown to TEST_STATEID.");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.FreeStateId(NfsV41ComplianceChecks.Bogus())).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "FREE_STATEID of an unknown stateid");
        }

        private static async Task DelegReturnAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("dr.txt", cancellationToken).ConfigureAwait(false);
            nfs_argop4 bogus = new nfs_argop4 { argop = nfs_opnum4.OP_DELEGRETURN, opdelegreturn = new DELEGRETURN4args { deleg_stateid = NfsV41ComplianceChecks.Bogus() } };
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), bogus).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "DELEGRETURN of an unknown stateid");
            nfs_argop4 open = new nfs_argop4 { argop = nfs_opnum4.OP_DELEGRETURN, opdelegreturn = new DELEGRETURN4args { deleg_stateid = file.OpenStateId } };
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), open).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "DELEGRETURN of an open stateid");
        }
    }
}
