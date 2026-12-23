namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 lock stateid lifetime: a lock stateid stays valid after LOCKU frees every lock while the file stays open
    /// (RFC 7530 9.1.4.4), and RELEASE_LOCKOWNER lets the same lock-owner start again with new_lock_owner (16.37, 16.10.5).
    /// The Linux client relies on both when a process locks, unlocks and locks again.
    /// </summary>
    internal static class Nfs40LockStateLifetimeComplianceCases
    {
        private const ulong ToEnd = ulong.MaxValue;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("LockStateIdSurvivesFullUnlock", "RFC 7530 9.1.4.4: after LOCKU frees all locks of a lock stateid, the stateid stays valid while the file is open, so LOCK with it and new_lock_owner FALSE succeeds", Names("LOCK", "LOCKU"), Names(), LockStateIdSurvivesFullUnlockAsync),
                Server("UnlockedRangeIsFreeForOthers", "RFC 7530 16.12 and 9.5: after LOCKU of the whole file and RELEASE_LOCKOWNER, another lock-owner of the same open-owner locks the first byte (the Linux lock, unlock, lock sequence)", Names("LOCK", "LOCKU", "RELEASE_LOCKOWNER"), Names(), UnlockedRangeIsFreeForOthersAsync),
                Server("LocksFollowRenamedFile", "RFC 7530 9.1.4.4 and 16.12: a locked file renamed by the client (as the Linux client renames an open file it removes) is unlocked by LOCKU at its new name, and a new file at the old name is not locked", Names("LOCK", "LOCKU", "RENAME"), Names(), LocksFollowRenamedFileAsync),
                Server("ReleasedLockOwnerStartsAgain", "RFC 7530 16.37 and 16.10.5: after LOCKU of all locks and RELEASE_LOCKOWNER, LOCK with new_lock_owner TRUE for the same lock-owner succeeds", Names("LOCK", "RELEASE_LOCKOWNER"), Names(), ReleasedLockOwnerStartsAgainAsync),
            };
        }

        private static async Task LockStateIdSurvivesFullUnlockAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "lifetime-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, opened.StateId, opened.NextSeqid++, client.ClientId, "lifetime-locker", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK of the whole file");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            COMPOUND4res unlocked = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(".nfs-silly"), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, lockState, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(unlocked, "LOCKU of the whole file");
            stateid4 afterUnlock = unlocked.resarray![1].oplocku!.lock_stateid!;
            COMPOUND4res relocked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockExisting(nfs_lock_type4.WRITE_LT, 0UL, 1UL, afterUnlock, 2U)).ConfigureAwait(false);
            Nfs40Check.Ok(relocked, "LOCK of the first byte with the lock stateid after every lock was freed");
        }

        private static async Task UnlockedRangeIsFreeForOthersAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "free-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, opened.StateId, opened.NextSeqid++, client.ClientId, "free-first", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK of the whole file by the first lock-owner");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, lockState, 1U)).ConfigureAwait(false), "LOCKU of the whole file");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(client.ClientId, "free-first")).ConfigureAwait(false), "RELEASE_LOCKOWNER of the first lock-owner");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 1UL, opened.StateId, opened.NextSeqid++, client.ClientId, "free-second", 0U)).ConfigureAwait(false), "LOCK of the first byte by a second lock-owner");
        }

        private static async Task LocksFollowRenamedFileAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "locked.txt", "rename-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, true, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, opened.StateId, opened.NextSeqid++, client.ClientId, "rename-first", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK of the whole file");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.SaveFh(), Nfs40Ops.Rename("locked.txt", ".nfs-silly")).ConfigureAwait(false), "RENAME of the locked file");
            COMPOUND4res unlocked = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(".nfs-silly"), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, lockState, 1U)).ConfigureAwait(false);
            Nfs40Check.Ok(unlocked, "LOCKU of the renamed file");
            stateid4 afterUnlock = Nfs40Check.Last(unlocked).oplocku!.lock_stateid!;

            Nfs40OpenedFile created = await client.OpenAsync(string.Empty, "locked.txt", "rename-second-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, true, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(created.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 1UL, created.StateId, created.NextSeqid++, client.ClientId, "rename-second", 0U)).ConfigureAwait(false), "LOCK of a new file at the old name by another lock-owner");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Lookup(".nfs-silly"), Nfs40Ops.LockExisting(nfs_lock_type4.WRITE_LT, 0UL, 1UL, afterUnlock, 2U)).ConfigureAwait(false), "LOCK of the renamed file again with its lock stateid");
        }

        private static async Task ReleasedLockOwnerStartsAgainAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "release-open", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res locked = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, opened.StateId, opened.NextSeqid++, client.ClientId, "release-locker", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(locked, "LOCK of the whole file");
            stateid4 lockState = locked.resarray![1].oplock!.resok4!.lock_stateid!;
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Unlock(nfs_lock_type4.WRITE_LT, 0UL, ToEnd, lockState, 1U)).ConfigureAwait(false), "LOCKU of the whole file");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.ReleaseLockOwner(client.ClientId, "release-locker")).ConfigureAwait(false), "RELEASE_LOCKOWNER without locks");
            COMPOUND4res again = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.LockNew(nfs_lock_type4.WRITE_LT, 0UL, 1UL, opened.StateId, opened.NextSeqid++, client.ClientId, "release-locker", 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(again, "LOCK with new_lock_owner TRUE for the released lock-owner");
        }
    }
}
