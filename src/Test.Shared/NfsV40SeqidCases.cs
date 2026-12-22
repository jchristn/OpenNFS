namespace Test.Shared
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// NFSv4.0 seqid and OPEN result-flag rules a Linux kernel client relies on (found by the cluster Docker case):
    /// RFC 7530 sections 9.1.7, 9.1.11, 16.10.5, and 16.16.5.
    /// </summary>
    internal static class NfsV40SeqidCases
    {
        private const string SuiteId = "NfsV40SeqidSuites";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "OpenErrorAdvancesOpenOwnerSeqid",
                    displayName: "RFC 7530 9.1.7: an OPEN that fails with NFS4ERR_SHARE_DENIED advances the open-owner seqid",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: OpenErrorAdvancesOpenOwnerSeqidAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "LockDeniedAdvancesSeqids",
                    displayName: "RFC 7530 9.1.7: LOCK NFS4ERR_DENIED advances the open-owner seqid (new lock-owner) and the lock-owner seqid (existing lock-owner)",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: LockDeniedAdvancesSeqidsAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "GraceErrorAdvancesSeqid",
                    displayName: "RFC 7530 9.1.7: OPEN NFS4ERR_GRACE advances the open-owner seqid of a known open-owner",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: GraceErrorAdvancesSeqidAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "NewOwnersAcceptAnyInitialSeqid",
                    displayName: "RFC 7530 9.1.11 and 16.10.5: a new open-owner and a new lock-owner may start at any seqid (Linux starts lock-owners at 0)",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: NewOwnersAcceptAnyInitialSeqidAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "OpenReportsPosixLockType",
                    displayName: "RFC 7530 16.16.5: OPEN sets OPEN4_RESULT_LOCKTYPE_POSIX when the host provides byte-range locking",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: OpenReportsPosixLockTypeAsync),
            };
        }

        private static async Task<ClusterStateV40Client> ConnectAsync(ClusterStateNode node, string name, byte seed, CancellationToken cancellationToken)
        {
            ClusterStateV40Client client = new ClusterStateV40Client(node, name, new byte[] { seed, seed, seed, seed, seed, seed, seed, seed });
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task OpenErrorAdvancesOpenOwnerSeqidAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client holder = await ConnectAsync(node, "seqid-open-holder", 41, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(node, "seqid-open-other", 42, cancellationToken).ConfigureAwait(false);
            Expect((await holder.OpenAsync("h", 1U, 2U, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Holder OPEN should succeed.");
            Expect((await other.OpenAsync("o", 1U, 0U, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Compatible OPEN should succeed.");
            uint before = other.PeekOpenSequence("o");
            ClusterStateOpenOutcome denied = await other.OpenAsync("o", 2U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(denied.Status == nfsstat4.NFS4ERR_SHARE_DENIED, "Writer OPEN must get NFS4ERR_SHARE_DENIED, got " + denied.Status + ".");

            other.SetOpenSequence("o", before);
            ClusterStateOpenOutcome stale = await other.OpenAsync("o", 1U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(stale.Status == nfsstat4.NFS4ERR_BAD_SEQID, "Reusing the seqid of the failed OPEN for a different request must get NFS4ERR_BAD_SEQID, got " + stale.Status + ".");
            other.SetOpenSequence("o", before + 1U);
            ClusterStateOpenOutcome next = await other.OpenAsync("o", 1U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(next.Status == nfsstat4.NFS4_OK, "The next seqid after the failed OPEN must be accepted, got " + next.Status + ".");
        }

        private static async Task LockDeniedAdvancesSeqidsAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client holder = await ConnectAsync(node, "seqid-lock-holder", 43, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client other = await ConnectAsync(node, "seqid-lock-other", 44, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome holderOpen = await holder.OpenAsync("h", 3U, 0U, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("o", 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect((await holder.LockAsync("h", holderOpen.StateId!, "hl", nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Holder LOCK should be granted.");

            uint openBefore = other.PeekOpenSequence("o");
            ClusterStateLockOutcome deniedNew = await other.LockAsync("o", otherOpen.StateId!, "ol", nfs_lock_type4.WRITE_LT, 0UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(deniedNew.Status == nfsstat4.NFS4ERR_DENIED, "New lock-owner LOCK must be denied, got " + deniedNew.Status + ".");
            Expect(other.PeekOpenSequence("o") == openBefore + 1U, "The client must have advanced the open-owner seqid.");
            ClusterStateLockOutcome granted = await other.LockAsync("o", otherOpen.StateId!, "ol", nfs_lock_type4.WRITE_LT, 20UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(granted.Status == nfsstat4.NFS4_OK, "A LOCK with the advanced open-owner seqid must be granted, got " + granted.Status + ".");

            uint lockBefore = other.PeekLockSequence("ol");
            ClusterStateLockOutcome deniedExisting = await other.LockAsync("o", otherOpen.StateId!, "ol", nfs_lock_type4.WRITE_LT, 5UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(deniedExisting.Status == nfsstat4.NFS4ERR_DENIED, "Existing lock-owner LOCK must be denied, got " + deniedExisting.Status + ".");
            other.SetLockSequence("ol", lockBefore);
            ClusterStateLockOutcome stale = await other.LockAsync("o", otherOpen.StateId!, "ol", nfs_lock_type4.WRITE_LT, 30UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(stale.Status == nfsstat4.NFS4ERR_BAD_SEQID, "Reusing the denied lock-owner seqid must get NFS4ERR_BAD_SEQID, got " + stale.Status + ".");
            other.SetLockSequence("ol", lockBefore + 1U);
            ClusterStateLockOutcome next = await other.LockAsync("o", otherOpen.StateId!, "ol", nfs_lock_type4.WRITE_LT, 30UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(next.Status == nfsstat4.NFS4_OK, "The next lock-owner seqid must be accepted, got " + next.Status + ".");
        }

        private static async Task GraceErrorAdvancesSeqidAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node = await CreateNodeAsync(store, "survivor", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-grace", 45, cancellationToken).ConfigureAwait(false);
            Expect((await client.OpenAsync("g", 1U, 0U, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "Setup OPEN should succeed.");
            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync("other-instance", cancellationToken: cancellationToken).ConfigureAwait(false);
            uint before = client.PeekOpenSequence("g");
            ClusterStateOpenOutcome grace = await client.OpenAsync("g", 1U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(grace.Status == nfsstat4.NFS4ERR_GRACE, "OPEN during grace must get NFS4ERR_GRACE, got " + grace.Status + ".");
            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            client.SetOpenSequence("g", before + 1U);
            ClusterStateOpenOutcome next = await client.OpenAsync("g", 1U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(next.Status == nfsstat4.NFS4_OK, "After NFS4ERR_GRACE the next seqid must be accepted, got " + next.Status + ".");
        }

        private static async Task NewOwnersAcceptAnyInitialSeqidAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-initial", 46, cancellationToken).ConfigureAwait(false);
            client.SetOpenSequence("start-at-seven", 7U);
            ClusterStateOpenOutcome open = await client.OpenAsync("start-at-seven", 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(open.Status == nfsstat4.NFS4_OK, "A new open-owner starting at seqid 7 must be accepted, got " + open.Status + ".");
            ClusterStateLockOutcome locked = await client.LockAsync("start-at-seven", open.StateId!, "linux-style", nfs_lock_type4.WRITE_LT, 0UL, 1UL, cancellationToken, newLockOwnerSequence: 0U).ConfigureAwait(false);
            Expect(locked.Status == nfsstat4.NFS4_OK, "A new lock-owner with lock_seqid 0 must be accepted, got " + locked.Status + ".");
            nfsstat4 unlock = await client.UnlockAsync("linux-style", nfs_lock_type4.WRITE_LT, 0UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(unlock == nfsstat4.NFS4_OK, "LOCKU with lock_seqid 1 after an initial 0 must be accepted, got " + unlock + ".");
        }

        private static async Task OpenReportsPosixLockTypeAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-posix", 47, cancellationToken).ConfigureAwait(false);
            Expect((await client.OpenAsync("p", 1U, 0U, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "OPEN should succeed.");
            Expect((client.LastOpenFlags & (uint)Nfs40Constants.OPEN4_RESULT_LOCKTYPE_POSIX) != 0U, "OPEN must set OPEN4_RESULT_LOCKTYPE_POSIX; Linux refuses fcntl locks with ENOLCK without it.");
        }
    }
}
