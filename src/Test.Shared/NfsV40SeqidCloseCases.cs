namespace Test.Shared
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// RFC 7530 section 9.1.7 for CLOSE, OPEN_DOWNGRADE, and LOCKU: an error other than the listed few, returned after the
    /// seqid check, advances the owner's seqid, because the client advances it.
    /// </summary>
    internal static class NfsV40SeqidCloseCases
    {
        private const string SuiteId = "NfsV40SeqidSuites";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "CloseLocksHeldAdvancesOpenOwnerSeqid",
                    displayName: "RFC 7530 9.1.7 and 16.2.4: CLOSE NFS4ERR_LOCKS_HELD advances the open-owner seqid",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: CloseLocksHeldAdvancesOpenOwnerSeqidAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "DowngradeInvalAdvancesOpenOwnerSeqid",
                    displayName: "RFC 7530 9.1.7 and 16.19.4: OPEN_DOWNGRADE NFS4ERR_INVAL (not a subset, or bad share bits) advances the open-owner seqid",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: DowngradeInvalAdvancesOpenOwnerSeqidAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "UnlockErrorAdvancesLockOwnerSeqid",
                    displayName: "RFC 7530 9.1.7: a LOCKU the host refuses advances the lock-owner seqid",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: UnlockErrorAdvancesLockOwnerSeqidAsync),
            };
        }

        private static async Task<ClusterStateV40Client> ConnectAsync(ClusterStateNode node, string name, byte seed, CancellationToken cancellationToken)
        {
            ClusterStateV40Client client = new ClusterStateV40Client(node, name, new byte[] { seed, seed, seed, seed, seed, seed, seed, seed });
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task CloseLocksHeldAdvancesOpenOwnerSeqidAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-close", 51, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("c", 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(open.Status == nfsstat4.NFS4_OK, "OPEN should succeed.");
            Expect((await client.LockAsync("c", open.StateId!, "cl", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "LOCK should be granted.");

            uint before = client.PeekOpenSequence("c");
            nfsstat4 held = await client.CloseAsync("c", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(held == nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE with a lock held must get NFS4ERR_LOCKS_HELD, got " + held + ".");
            client.SetOpenSequence("c", before);
            nfsstat4 replayed = await client.CloseAsync("c", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(replayed == nfsstat4.NFS4ERR_LOCKS_HELD, "Repeating the refused CLOSE with its seqid is a replay (RFC 7530 9.1.7) and must get the cached NFS4ERR_LOCKS_HELD, got " + replayed + ".");
            client.SetOpenSequence("c", before - 1U);
            nfsstat4 stale = await client.CloseAsync("c", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(stale == nfsstat4.NFS4ERR_BAD_SEQID, "A seqid before the refused CLOSE's must get NFS4ERR_BAD_SEQID, got " + stale + ".");

            client.SetOpenSequence("c", before + 1U);
            Expect(await client.UnlockAsync("cl", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false) == nfsstat4.NFS4_OK, "LOCKU should succeed.");
            nfsstat4 closed = await client.CloseAsync("c", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(closed == nfsstat4.NFS4_OK, "CLOSE with the advanced seqid must succeed, got " + closed + ".");
        }

        private static async Task DowngradeInvalAdvancesOpenOwnerSeqidAsync(CancellationToken cancellationToken)
        {
            ClusterStateNode node = await CreateNodeAsync(null, "single", cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-downgrade", 52, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("d", 1U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(open.Status == nfsstat4.NFS4_OK, "OPEN should succeed.");

            uint before = client.PeekOpenSequence("d");
            ClusterStateOpenOutcome notSubset = await client.DowngradeAsync("d", open.StateId!, 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(notSubset.Status == nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to a wider access must get NFS4ERR_INVAL, got " + notSubset.Status + ".");
            Expect(client.PeekOpenSequence("d") == before + 1U, "The client must have advanced the open-owner seqid.");
            ClusterStateOpenOutcome badBits = await client.DowngradeAsync("d", open.StateId!, 0U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(badBits.Status == nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE with share_access 0 must get NFS4ERR_INVAL, got " + badBits.Status + ".");

            client.SetOpenSequence("d", before + 1U);
            nfsstat4 stale = await client.CloseAsync("d", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(stale == nfsstat4.NFS4ERR_BAD_SEQID, "Reusing the seqid of a refused OPEN_DOWNGRADE must get NFS4ERR_BAD_SEQID, got " + stale + ".");
            client.SetOpenSequence("d", before + 2U);
            nfsstat4 closed = await client.CloseAsync("d", open.StateId!, cancellationToken).ConfigureAwait(false);
            Expect(closed == nfsstat4.NFS4_OK, "CLOSE after two refused OPEN_DOWNGRADEs must use the seqid advanced twice, got " + closed + ".");
        }

        private static async Task UnlockErrorAdvancesLockOwnerSeqidAsync(CancellationToken cancellationToken)
        {
            RefusingUnlockNfsLocking? refusing = null;
            ClusterStateNode node = await CreateNodeAsync(
                null,
                "single",
                cancellationToken,
                wrapLocking: inner =>
                {
                    refusing = new RefusingUnlockNfsLocking(inner);
                    return refusing;
                }).ConfigureAwait(false);
            ClusterStateV40Client client = await ConnectAsync(node, "seqid-locku", 53, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("u", 3U, 0U, cancellationToken).ConfigureAwait(false);
            Expect(open.Status == nfsstat4.NFS4_OK, "OPEN should succeed.");
            Expect((await client.LockAsync("u", open.StateId!, "ul", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false)).Status == nfsstat4.NFS4_OK, "LOCK should be granted.");

            uint before = client.PeekLockSequence("ul");
            refusing!.RefuseUnlocks = true;
            nfsstat4 refused = await client.UnlockAsync("ul", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false);
            Expect(refused != nfsstat4.NFS4_OK && refused != nfsstat4.NFS4ERR_BAD_SEQID, "The refused LOCKU must fail past the seqid check, got " + refused + ".");
            refusing.RefuseUnlocks = false;
            client.SetLockSequence("ul", before);
            nfsstat4 stale = await client.UnlockAsync("ul", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false);
            Expect(stale == nfsstat4.NFS4ERR_BAD_SEQID, "Reusing the seqid of the refused LOCKU must get NFS4ERR_BAD_SEQID, got " + stale + ".");
            client.SetLockSequence("ul", before + 1U);
            nfsstat4 unlocked = await client.UnlockAsync("ul", nfs_lock_type4.WRITE_LT, 0UL, 4UL, cancellationToken).ConfigureAwait(false);
            Expect(unlocked == nfsstat4.NFS4_OK, "LOCKU with the advanced lock-owner seqid must succeed, got " + unlocked + ".");
        }
    }
}
