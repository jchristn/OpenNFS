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
    /// NFSv4.0 byte-range locking: LOCK, LOCKT, LOCKU and RELEASE_LOCKOWNER (RFC 7530 Sections 16.10 to 16.12 and
    /// 16.37, locking in Section 9) on a host that does not implement INfsLocking (the server arbitrates the locks).
    /// </summary>
    internal static class Nfs40LockComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("LockPositive", "RFC 7530 16.10: LOCK by a new lock-owner returns a lock stateid; the same owner extends its lock with the existing stateid and the seqid advances", Names("LOCK"), Names(), LockPositiveAsync),
                Server("LockDenied", "RFC 7530 16.10: a conflicting LOCK is NFS4ERR_DENIED with the holder's offset, length, type and owner; read locks share", Names("LOCK"), Names("LOCK:NFS4ERR_DENIED"), LockDeniedAsync),
                ServerRaw("LockOpenModeAndOldStateId", "RFC 7530 16.10.4 and 9.1.4.2: a WRITE_LT under a read-only open is NFS4ERR_OPENMODE, and LOCKU with a lock stateid older than the current one is NFS4ERR_OLD_STATEID", Names("LOCK", "LOCKU"), Names("LOCK:NFS4ERR_OPENMODE", "LOCKU:NFS4ERR_OLD_STATEID"), cancellationToken => WithServerAsync(LockOpenModeAndOldStateIdAsync, cancellationToken), KnownViolations.LockOpenModeAndOldStateId),
                Server("LockErrors", "RFC 7530 16.10: LOCK errors INVAL (zero length or overflowing range), BAD_STATEID, BAD_SEQID, ISDIR and NOFILEHANDLE", Names("LOCK"), Names("LOCK:NFS4ERR_INVAL", "LOCK:NFS4ERR_BAD_STATEID", "LOCK:NFS4ERR_BAD_SEQID", "LOCK:NFS4ERR_ISDIR", "LOCK:NFS4ERR_NOFILEHANDLE"), LockErrorsAsync),
                Server("LockTestPositiveAndErrors", "RFC 7530 16.11: LOCKT succeeds when nothing conflicts and is NFS4ERR_DENIED with the holder otherwise; INVAL, ISDIR, STALE_CLIENTID and NOFILEHANDLE", Names("LOCKT"), Names("LOCKT:NFS4ERR_DENIED", "LOCKT:NFS4ERR_INVAL", "LOCKT:NFS4ERR_ISDIR", "LOCKT:NFS4ERR_STALE_CLIENTID", "LOCKT:NFS4ERR_NOFILEHANDLE"), LockTestAsync),
                Server("UnlockPositiveAndErrors", "RFC 7530 16.12: LOCKU releases the range and returns the next lock stateid; INVAL, BAD_STATEID, BAD_SEQID and NOFILEHANDLE", Names("LOCKU"), Names("LOCKU:NFS4ERR_INVAL", "LOCKU:NFS4ERR_BAD_STATEID", "LOCKU:NFS4ERR_BAD_SEQID", "LOCKU:NFS4ERR_NOFILEHANDLE"), UnlockAsync),
                Server("ReleaseLockOwner", "RFC 7530 16.37: RELEASE_LOCKOWNER is NFS4ERR_LOCKS_HELD while the owner holds locks, then frees its state; an unknown owner succeeds and an unknown client ID is NFS4ERR_STALE_CLIENTID", Names("RELEASE_LOCKOWNER"), Names("RELEASE_LOCKOWNER:NFS4ERR_LOCKS_HELD", "RELEASE_LOCKOWNER:NFS4ERR_STALE_CLIENTID"), ReleaseLockOwnerAsync),
            };
        }

        private static async Task LockPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "lock-open-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 4UL, opened.StateId, opened.NextSeqid++, client.ClientId, "lock-owner", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK by a new lock-owner");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.That(lockState.other?.Length == 12 && !lockState.other.AsSpan().SequenceEqual(opened.StateId.other), "The lock stateid is distinct from the open stateid (RFC 7530 9.1.4.1).");

            COMPOUND4res extended = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockExisting(nfs_lock_type4.WRITE_LT, 4UL, 4UL, lockState, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(extended, "LOCK by the existing lock-owner");
            stateid4 next = extended.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.That(next.other.AsSpan().SequenceEqual(lockState.other) && next.seqid == lockState.seqid + 1U, "The existing lock stateid comes back with the next seqid.");

            COMPOUND4res toEnd = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockExisting(nfs_lock_type4.READ_LT, 100UL, ulong.MaxValue, next, 2U)).ConfigureAwait(false);
            Nfs40Check.Ok(toEnd, "LOCK to end of file (length NFS4_UINT64_MAX)");
            COMPOUND4res free = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 50UL, 10UL, client.ClientId, "someone-else")).ConfigureAwait(false);
            Nfs40Check.Ok(free, "LOCKT of an unlocked range between the locks");
        }

        private static async Task LockDeniedAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile first = await client.OpenAsync(string.Empty, "file.txt", "deny-open-a", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile second = await client.OpenAsync(string.Empty, "file.txt", "deny-open-b", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(first.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 10UL, 20UL, first.StateId, first.NextSeqid++, client.ClientId, "holder", 0U)).ConfigureAwait(false), "LOCK by the holder");
            COMPOUND4res denied = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(second.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 25UL, 10UL, second.StateId, second.NextSeqid++, client.ClientId, "contender", 0U)).ConfigureAwait(false);
            nfs_resop4 result = Nfs40Check.Fails(denied, nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_DENIED, "LOCK of an overlapping range");
            LOCK4denied conflict = result.oplock!.denied!;
            Nfs40Check.That(conflict.offset!.Value == 10UL && conflict.length!.Value == 20UL, "LOCK4denied names the holder's range.");
            Nfs40Check.That(conflict.locktype == nfs_lock_type4.WRITE_LT, "LOCK4denied names the holder's lock type.");
            Nfs40Check.That(Encoding.UTF8.GetString(conflict.owner!.owner!) == "holder" && conflict.owner.clientid!.Value == client.ClientId, "LOCK4denied names the holder's lock-owner.");

            Nfs40OpenedFile third = await client.OpenAsync(string.Empty, "file.txt", "deny-open-c", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(third.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 100UL, 10UL, third.StateId, third.NextSeqid++, client.ClientId, "reader-1", 0U)).ConfigureAwait(false), "READ_LT");
            Nfs40OpenedFile fourth = await client.OpenAsync(string.Empty, "file.txt", "deny-open-d", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(fourth.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 105UL, 10UL, fourth.StateId, fourth.NextSeqid++, client.ClientId, "reader-2", 0U)).ConfigureAwait(false), "An overlapping READ_LT by another owner is granted");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(second.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITEW_LT, 100UL, 1UL, second.StateId, second.NextSeqid++, client.ClientId, "contender-2", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_DENIED, "WRITEW_LT over read locks (the server need not block, RFC 7530 9.4)");
        }

        private static async Task LockOpenModeAndOldStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile reader = await client.OpenAsync(string.Empty, "file.txt", "openmode-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(reader.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 5UL, reader.StateId, reader.NextSeqid++, client.ClientId, "openmode-writer", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_OPENMODE, "WRITE_LT under an open for READ only");
            Nfs40OpenedFile both = await client.OpenAsync(string.Empty, "file.txt", "old-lock-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(both.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 10UL, both.StateId, both.NextSeqid++, client.ClientId, "old-locker", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK");
            stateid4 first = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(both.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 5UL, first, 1U)).ConfigureAwait(false), "LOCKU of the first half");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(both.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 5UL, 5UL, first, 2U)).ConfigureAwait(false), nfs_opnum4.OP_LOCKU, nfsstat4.NFS4ERR_OLD_STATEID, "LOCKU with the lock stateid before the last LOCKU");
        }

        private static async Task LockErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "lock-errors-open", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 5UL, Nfs40OpenComplianceCases.Bogus(8), opened.NextSeqid, client.ClientId, "bogus", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_BAD_STATEID, "LOCK with an open stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 5UL, opened.StateId, opened.NextSeqid + 7U, client.ClientId, "bad-seqid", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_BAD_SEQID, "LOCK with a wrong open-owner seqid");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 5UL, opened.StateId, opened.NextSeqid, client.ClientId, "dir", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_ISDIR, "LOCK with a directory as the current filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 5UL, opened.StateId, opened.NextSeqid, client.ClientId, "none", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_NOFILEHANDLE, "LOCK without a filehandle");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 0UL, opened.StateId, opened.NextSeqid, client.ClientId, "zero", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_INVAL, "LOCK of length zero (RFC 7530 16.10.4)");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, ulong.MaxValue - 5UL, 10UL, opened.StateId, opened.NextSeqid, client.ClientId, "overflow", 0U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_INVAL, "LOCK whose offset plus length passes 2^64 (RFC 7530 16.10.4)");
        }

        private static async Task LockTestAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "lockt-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, ulong.MaxValue, client.ClientId, "tester")).ConfigureAwait(false), "LOCKT with no locks held");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.READ_LT, 0UL, 8UL, opened.StateId, opened.NextSeqid++, client.ClientId, "lockt-holder", 0U)).ConfigureAwait(false), "READ_LT");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.READ_LT, 0UL, 8UL, client.ClientId, "tester")).ConfigureAwait(false), "LOCKT READ_LT against a read lock");
            COMPOUND4res denied = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 4UL, 1UL, client.ClientId, "tester")).ConfigureAwait(false);
            nfs_resop4 result = Nfs40Check.Fails(denied, nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_DENIED, "LOCKT WRITE_LT against a read lock");
            LOCK4denied conflict = result.oplockt!.denied!;
            Nfs40Check.That(conflict.offset!.Value == 0UL && conflict.length!.Value == 8UL && conflict.locktype == nfs_lock_type4.READ_LT, "LOCKT names the holder's lock.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, 8UL, client.ClientId, "lockt-holder")).ConfigureAwait(false), "LOCKT by the holder itself does not conflict");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.READ_LT, 0UL, 0UL, client.ClientId, "tester")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_INVAL, "LOCKT of length zero");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.LockTest(nfs_lock_type4.READ_LT, 0UL, 1UL, client.ClientId, "tester")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_ISDIR, "LOCKT of a directory");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.READ_LT, 0UL, 1UL, 0x0BADC0DEUL, "tester")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_STALE_CLIENTID, "LOCKT with an unknown client ID");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.LockTest(nfs_lock_type4.READ_LT, 0UL, 1UL, client.ClientId, "tester")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_NOFILEHANDLE, "LOCKT without a filehandle");
        }

        private static async Task UnlockAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "locku-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 10UL, opened.StateId, opened.NextSeqid++, client.ClientId, "locku-owner", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            uint lockSeqid = 1U;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 5UL, Nfs40OpenComplianceCases.Bogus(9), lockSeqid)).ConfigureAwait(false), nfs_opnum4.OP_LOCKU, nfsstat4.NFS4ERR_BAD_STATEID, "LOCKU of a lock stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 5UL, lockState, lockSeqid + 6U)).ConfigureAwait(false), nfs_opnum4.OP_LOCKU, nfsstat4.NFS4ERR_BAD_SEQID, "LOCKU with a wrong lock-owner seqid");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 5UL, lockState, lockSeqid)).ConfigureAwait(false), nfs_opnum4.OP_LOCKU, nfsstat4.NFS4ERR_NOFILEHANDLE, "LOCKU without a filehandle");

            COMPOUND4res unlocked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 5UL, lockState, lockSeqid++)).ConfigureAwait(false);
            Nfs40Check.Ok(unlocked, "LOCKU of the first half");
            stateid4 next = Nfs40Check.Last(unlocked).oplocku!.lock_stateid!;
            Nfs40Check.That(next.other.AsSpan().SequenceEqual(lockState.other) && next.seqid > lockState.seqid, "LOCKU returns the lock stateid with a newer seqid.");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 0UL, 5UL, client.ClientId, "observer")).ConfigureAwait(false), "The unlocked half is free");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockTest(nfs_lock_type4.WRITE_LT, 5UL, 5UL, client.ClientId, "observer")).ConfigureAwait(false), nfs_opnum4.OP_LOCKT, nfsstat4.NFS4ERR_DENIED, "The other half stays locked");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 5UL, 5UL, next, lockSeqid++)).ConfigureAwait(false), "LOCKU of the second half");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 0UL, next, lockSeqid)).ConfigureAwait(false), nfs_opnum4.OP_LOCKU, nfsstat4.NFS4ERR_INVAL, "LOCKU of length zero");
        }

        private static async Task ReleaseLockOwnerAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "release-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 10UL, opened.StateId, opened.NextSeqid++, client.ClientId, "release-owner", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(client.ClientId, "release-owner")).ConfigureAwait(false), nfs_opnum4.OP_RELEASE_LOCKOWNER, nfsstat4.NFS4ERR_LOCKS_HELD, "RELEASE_LOCKOWNER while the owner holds a lock");
            COMPOUND4res unlocked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 10UL, lockState, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(unlocked, "LOCKU");
            stateid4 released = Nfs40Check.Last(unlocked).oplocku!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(client.ClientId, "release-owner")).ConfigureAwait(false), "RELEASE_LOCKOWNER of an owner without locks");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockExisting(nfs_lock_type4.WRITE_LT, 0UL, 1UL, released, 2U)).ConfigureAwait(false), nfs_opnum4.OP_LOCK, nfsstat4.NFS4ERR_BAD_STATEID, "The released owner's lock stateid is no longer valid (RFC 7530 16.37.4)");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 1UL, opened.StateId, opened.NextSeqid++, client.ClientId, "release-owner", 0U)).ConfigureAwait(false), "The released owner can lock again as a new lock-owner");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(client.ClientId, "never-seen")).ConfigureAwait(false), "RELEASE_LOCKOWNER of an unknown owner");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(0x0BADC0DEUL, "release-owner")).ConfigureAwait(false), nfs_opnum4.OP_RELEASE_LOCKOWNER, nfsstat4.NFS4ERR_STALE_CLIENTID, "RELEASE_LOCKOWNER with an unknown client ID");
        }
    }
}
