namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;
    using V40 = OpenNFS.Protocol.V40.Generated;
    using V41 = OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Suite for the state an administrator takes away: <see cref="OpenNfsServer.RevokeOpenAsync"/>,
    /// <see cref="OpenNfsServer.RevokeLocksAsync"/> and <see cref="OpenNfsServer.RevokeClientAsync"/>.
    /// </summary>
    public static class StateRevocationSuites
    {
        private const string SuiteId = "StateRevocationSuites";
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const uint DenyWrite = 2U;
        private const uint AdminStateRevoked = (uint)V41.Nfs41Constants.SEQ4_STATUS_ADMIN_STATE_REVOKED;
        private static readonly byte[] _LockOwner = Encoding.UTF8.GetBytes("lock-owner");

        /// <summary>
        /// Creates the revocation suite catalog.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                Case("V40RevokeLocks", "NFSv4.0: revoked locks answer ADMIN_REVOKED, are free for others, and the same owner may lock again", V40RevokeLocksAsync),
                Case("V40RevokeOpen", "NFSv4.0: a revoked open answers ADMIN_REVOKED with its locks, frees its share reservation, and the owner may open again", V40RevokeOpenAsync),
                Case("V40RevokeClient", "NFSv4.0: a client whose state was revoked keeps its client ID and may open again", V40RevokeClientAsync),
                Case("V40RevokeDuringLock", "NFSv4.0: a LOCK the host grants while its open is revoked leaves no lock behind", V40RevokeDuringLockAsync),
                Case("V40LockAgainDuringRevoke", "NFSv4.0: the lock an owner takes while its revoked one is still being released stays", V40LockAgainDuringRevokeAsync),
                Case("V41LockAgainDuringRevoke", "NFSv4.1: the lock an owner takes while its revoked one is still being released stays", V41LockAgainDuringRevokeAsync),
                Case("V41RevokeWithoutFlag", "NFSv4.1: with ReportRevokedState false the stateids answer ADMIN_REVOKED and SEQUENCE raises no flag", V41RevokeWithoutFlagAsync),
                Case("RevokeUnknown", "Revoking what the server does not hold does nothing", RevokeUnknownAsync),
            };
            foreach (uint minorVersion in new[] { 1U, 2U })
            {
                string name = "NFSv4." + minorVersion + ": ";
                string prefix = "V4" + minorVersion;
                cases.Add(Case(prefix + "RevokeLocks", name + "revoked locks answer ADMIN_REVOKED and raise the SEQUENCE flag until FREE_STATEID; the lock taken afterwards stays", token => V41RevokeLocksAsync(minorVersion, token)));
                cases.Add(Case(prefix + "RevokeOpen", name + "a revoked open and its locks answer ADMIN_REVOKED; the open made afterwards stays when the old one is freed", token => V41RevokeOpenAsync(minorVersion, token)));
                cases.Add(Case(prefix + "RevokeClient", name + "a client whose state was revoked keeps its session and its later state", token => V41RevokeClientAsync(minorVersion, token)));
                cases.Add(Case(prefix + "RevokeDuringLock", name + "a LOCK the host grants while its open is revoked leaves no lock behind", token => V41RevokeDuringLockAsync(minorVersion, token)));
            }

            cases.AddRange(StateRevocationLinuxCases.CreateCases(SuiteId, DockerInteropEnvironmentProbe.Current));
            return new TestSuiteDescriptor(suiteId: SuiteId, displayName: "State Revocation", cases: cases);
        }

        private static TestCaseDescriptor Case(string id, string name, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: id,
                displayName: name,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }

        // ---------------------------------------------------------------- NFSv4.0

        private static async Task V40RevokeLocksAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            V40.stateid4 locked = await V40LockAsync(client, open, "l", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(client, open, "l", 100UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            NfsStateLock held = store.LastLock!;
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4ERR_DENIED, cancellationToken).ConfigureAwait(false);

            ExpectRevoked(await client.Node.Server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken).ConfigureAwait(false), 0, 1);
            await ExpectLockRecordAsync(store, held, false, cancellationToken).ConfigureAwait(false);
            Equal(await client.ReadAsync(locked, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ with the revoked lock stateid");
            Equal(await client.ReadAsync(open.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "READ with the open stateid");

            // The other client can have both ranges; it gives them back.
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(other, otherOpen, "xl", 100UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            Equal(await other.UnlockAsync("xl", V40.nfs_lock_type4.WRITE_LT, 0UL, ulong.MaxValue, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "the other client's LOCKU");

            // LOCKU of the revoked stateid advances the lock owner's seqid (RFC 7530 9.1.7).
            Equal(await client.UnlockAsync("l", V40.nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "LOCKU");
            client.ForgetLock("l");
            ClusterStateLockOutcome again = await client.LockAsync("o", open.StateId!, "l", V40.nfs_lock_type4.WRITE_LT, 0UL, 10UL, cancellationToken).ConfigureAwait(false);
            Equal(again.Status, V40.nfsstat4.NFS4_OK, "LOCK by the same owner after the revocation");
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4ERR_DENIED, cancellationToken).ConfigureAwait(false);
        }

        private static async Task V40RevokeOpenAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("o", AccessBoth, DenyWrite, cancellationToken).ConfigureAwait(false);
            string openKey = store.LastOpen!.OpenKey;
            V40.stateid4 locked = await V40LockAsync(client, open, "l", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            Equal((await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false)).Status, V40.nfsstat4.NFS4ERR_SHARE_DENIED, "the other client's OPEN");

            ExpectRevoked(await client.Node.Server.RevokeOpenAsync(openKey, cancellationToken).ConfigureAwait(false), 1, 1);
            ExpectRevoked(await client.Node.Server.RevokeOpenAsync(openKey, cancellationToken).ConfigureAwait(false), 0, 0);
            Equal(await client.ReadAsync(open.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ with the open stateid");
            Equal(await client.ReadAsync(locked, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ with the lock stateid");
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);

            // CLOSE of a revoked open advances the owner's seqid, which the next OPEN relies on.
            Equal(await client.CloseAsync("o", open.StateId!, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "CLOSE");
            ClusterStateOpenOutcome again = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Equal(again.Status, V40.nfsstat4.NFS4_OK, "OPEN after the revocation");
            Equal(await client.ReadAsync(again.StateId!, 50UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "READ with the new open");
            Equal(await client.CloseAsync("o", again.StateId!, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "CLOSE of the new open");
        }

        private static async Task V40RevokeClientAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome first = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome second = await client.OpenAsync("p", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(client, first, "l", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);

            ExpectRevoked(await client.Node.Server.RevokeClientAsync(store.LastLock!.ClientKey, cancellationToken).ConfigureAwait(false), 2, 1);
            foreach (ClusterStateOpenOutcome open in new[] { first, second })
            {
                Equal(await client.ReadAsync(open.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ");
            }

            Equal(await client.RenewAsync(cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "RENEW");
            Equal(await other.ReadAsync(otherOpen.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "the other client's READ");
            Equal((await client.OpenAsync("q", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false)).Status, V40.nfsstat4.NFS4_OK, "OPEN after the revocation");
        }

        private static async Task V40RevokeDuringLockAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            string openKey = store.LastOpen!.OpenKey;
            store.AfterNextLockGrant = () => client.Node.Server.RevokeOpenAsync(openKey, cancellationToken);
            await V40LockAsync(client, open, "l", 0UL, V40.nfsstat4.NFS4ERR_ADMIN_REVOKED, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
        }

        private static async Task V40LockAgainDuringRevokeAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome otherOpen = await other.OpenAsync("x", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            await V40LockAsync(client, open, "l", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken).ConfigureAwait(false);
            NfsStateLock held = store.LastLock!;
            client.ForgetLock("l");
            Task<V40.stateid4>? again = null;
            store.BeforeNextLockRelease = async () =>
            {
                again = V40LockAsync(client, open, "l", 0UL, V40.nfsstat4.NFS4_OK, cancellationToken);
                await Task.WhenAny(again, Task.Delay(300, cancellationToken)).ConfigureAwait(false);
            };
            ExpectRevoked(await client.Node.Server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken).ConfigureAwait(false), 0, 1);
            await again!.ConfigureAwait(false);
            await V40LockAsync(other, otherOpen, "xl", 0UL, V40.nfsstat4.NFS4ERR_DENIED, cancellationToken).ConfigureAwait(false);
        }

        private static async Task V41LockAgainDuringRevokeAsync(CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", 1U, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, byte[] file) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);
            NfsStateLock held = server.Store.LastLock!;
            Task<V41.stateid4>? again = null;
            server.Store.BeforeNextLockRelease = async () =>
            {
                again = LockAsync(client, file, open, 0UL, cancellationToken);
                await Task.WhenAny(again, Task.Delay(300, cancellationToken)).ConfigureAwait(false);
            };
            ExpectRevoked(await server.Server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken).ConfigureAwait(false), 0, 1);
            await again!.ConfigureAwait(false);
            await ExpectLockRecordAsync(server.Store, held, true, cancellationToken).ConfigureAwait(false);
        }

        private static async Task RevokeUnknownAsync(CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            (ClusterStateV40Client client, ClusterStateV40Client other) = await CreateV40ClientsAsync(store, cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("o", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            string openKey = store.LastOpen!.OpenKey;
            OpenNfsServer elsewhere = other.Node.Server;
            ExpectRevoked(await elsewhere.RevokeOpenAsync(openKey, cancellationToken).ConfigureAwait(false), 0, 0);
            ExpectRevoked(await elsewhere.RevokeClientAsync("nobody", cancellationToken).ConfigureAwait(false), 0, 0);
            ExpectRevoked(await elsewhere.RevokeLocksAsync("nobody", new NfsLockOwner("nfs4:1", new byte[9], 0), "file", cancellationToken).ConfigureAwait(false), 0, 0);
            Equal(await client.ReadAsync(open.StateId!, 0UL, 1U, cancellationToken).ConfigureAwait(false), V40.nfsstat4.NFS4_OK, "READ");
        }

        private static async Task<(ClusterStateV40Client Client, ClusterStateV40Client Other)> CreateV40ClientsAsync(INfsStateStore store, CancellationToken cancellationToken)
        {
            ClusterStateV40Client client = new ClusterStateV40Client(await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false), "revoked", new byte[8]);
            ClusterStateV40Client other = new ClusterStateV40Client(await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false), "other", new byte[8]);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await other.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return (client, other);
        }

        private static async Task<V40.stateid4> V40LockAsync(ClusterStateV40Client client, ClusterStateOpenOutcome open, string owner, ulong offset, V40.nfsstat4 expected, CancellationToken cancellationToken)
        {
            string openOwner = client.Node.InstanceId == "node-1" ? "o" : "x";
            ClusterStateLockOutcome outcome = await client.LockAsync(openOwner, open.StateId!, owner, V40.nfs_lock_type4.WRITE_LT, offset, 10UL, cancellationToken).ConfigureAwait(false);
            Equal(outcome.Status, expected, "LOCK at " + offset + " by " + owner);
            return outcome.LockStateId!;
        }

        // ---------------------------------------------------------------- NFSv4.1 and NFSv4.2

        private static async Task V41RevokeLocksAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", minorVersion, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient other = await server.ConnectAsync("other", minorVersion, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, byte[] file) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 otherOpen, _) = await OpenAsync(other, DenyNone, cancellationToken).ConfigureAwait(false);
            V41.stateid4 locked = await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);
            NfsStateLock held = server.Store.LastLock!;
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags before");

            ExpectRevoked(await server.Server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken).ConfigureAwait(false), 0, 1);
            await ExpectLockRecordAsync(server.Store, held, false, cancellationToken).ConfigureAwait(false);
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), AdminStateRevoked, "the flags after");
            Equal(await FlagsAsync(other, cancellationToken).ConfigureAwait(false), 0U, "the other client's flags");
            Equal(await TestAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "TEST_STATEID of the lock");
            Equal(await TestAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "TEST_STATEID of the open");
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, Nfs41WireOps.Read(locked, 0UL, 1U)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ with the revoked lock");
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, Nfs41WireOps.Unlock(V41.nfs_lock_type4.WRITE_LT, 0UL, 10UL, locked)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "LOCKU of the revoked lock");

            // Another client can have the range.
            V41.stateid4 otherLock = await LockAsync(other, file, otherOpen, 0UL, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await SendAsync(other, file, cancellationToken, Nfs41WireOps.Unlock(V41.nfs_lock_type4.WRITE_LT, 0UL, 10UL, otherLock)).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "the other client's LOCKU");

            // The same owner locks again before it frees the old stateid: freeing must not touch the new lock.
            V41.stateid4 again = await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);
            Expect(!again.other!.AsSpan().SequenceEqual(locked.other), "The new lock must have its own stateid.");
            Equal(await FreeAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID");
            Equal(await FreeAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_BAD_STATEID, "a second FREE_STATEID");
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags after FREE_STATEID");
            Equal(await TestAsync(client, again, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "TEST_STATEID of the new lock");
            Nfs41WireAssert.Final(await SendAsync(other, file, cancellationToken, LockOf(otherOpen, 0UL)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_DENIED, "the other client's LOCK over the new lock");
            await ExpectLockRecordAsync(server.Store, held, true, cancellationToken).ConfigureAwait(false);
        }

        private static async Task V41RevokeWithoutFlagAsync(CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken, reportRevokedState: false).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", 1U, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, byte[] file) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            V41.stateid4 locked = await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);
            ExpectRevoked(await server.Server.RevokeClientAsync(server.Store.LastLock!.ClientKey, cancellationToken).ConfigureAwait(false), 1, 1);
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags");
            Equal(await TestAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "TEST_STATEID of the open");
            Equal(await FreeAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID of the lock");
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags with the open still to free");
            Equal(await FreeAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID of the open");
        }

        private static async Task V41RevokeOpenAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", minorVersion, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient other = await server.ConnectAsync("other", minorVersion, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, byte[] file) = await OpenAsync(client, DenyWrite, cancellationToken).ConfigureAwait(false);
            string openKey = server.Store.LastOpen!.OpenKey;
            V41.stateid4 locked = await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);

            ExpectRevoked(await server.Server.RevokeOpenAsync(openKey, cancellationToken).ConfigureAwait(false), 1, 1);
            ExpectRevoked(await server.Server.RevokeOpenAsync(openKey, cancellationToken).ConfigureAwait(false), 0, 0);
            Equal(await TestAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "TEST_STATEID of the open");
            Equal(await TestAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "TEST_STATEID of the lock");
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, Nfs41WireOps.Read(open, 0UL, 1U)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "READ with the revoked open");
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, Nfs41WireOps.Close(open)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "CLOSE of the revoked open");

            // The deny went with the open. The same open owner opens and locks again before it frees anything.
            (V41.stateid4 otherOpen, _) = await OpenAsync(other, DenyNone, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 again, _) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(!again.other!.AsSpan().SequenceEqual(open.other), "The new open must have its own stateid.");
            V41.stateid4 lockedAgain = await LockAsync(client, file, again, 0UL, cancellationToken).ConfigureAwait(false);
            NfsStateLock held = server.Store.LastLock!;
            Equal(await FreeAsync(client, locked, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID of the lock");
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), AdminStateRevoked, "the flags with the open still to free");
            Equal(await FreeAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID of the open");
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags after FREE_STATEID");
            Equal(await TestAsync(client, again, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "TEST_STATEID of the new open");
            Equal(await TestAsync(client, lockedAgain, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "TEST_STATEID of the new lock");
            Nfs41WireAssert.Final(await SendAsync(other, file, cancellationToken, LockOf(otherOpen, 0UL)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_DENIED, "the other client's LOCK over the new lock");
            await ExpectLockRecordAsync(server.Store, held, true, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, Nfs41WireOps.Close(again)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE of the new open while it holds a lock");
        }

        private static async Task V41RevokeClientAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", minorVersion, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient other = await server.ConnectAsync("other", minorVersion, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 otherOpen, byte[] file) = await OpenAsync(other, DenyNone, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, _) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            await LockAsync(client, file, open, 0UL, cancellationToken).ConfigureAwait(false);

            ExpectRevoked(await server.Server.RevokeClientAsync(server.Store.LastLock!.ClientKey, cancellationToken).ConfigureAwait(false), 1, 1);
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), AdminStateRevoked, "the flags");
            Equal(await TestAsync(other, otherOpen, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "the other client's open");
            (V41.stateid4 again, _) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);

            // Freeing the open alone frees its locks too.
            Equal(await FreeAsync(client, open, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "FREE_STATEID of the open");
            Equal(await FlagsAsync(client, cancellationToken).ConfigureAwait(false), 0U, "the flags after FREE_STATEID");
            Equal(await TestAsync(client, again, cancellationToken).ConfigureAwait(false), V41.nfsstat4.NFS4_OK, "TEST_STATEID of the new open");
        }

        private static async Task V41RevokeDuringLockAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            await using RevocationServer server = await RevocationServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await server.ConnectAsync("revoked", minorVersion, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient other = await server.ConnectAsync("other", minorVersion, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 otherOpen, byte[] file) = await OpenAsync(other, DenyNone, cancellationToken).ConfigureAwait(false);
            (V41.stateid4 open, _) = await OpenAsync(client, DenyNone, cancellationToken).ConfigureAwait(false);
            string openKey = server.Store.LastOpen!.OpenKey;
            server.Store.AfterNextLockGrant = () => server.Server.RevokeOpenAsync(openKey, cancellationToken);
            Nfs41WireAssert.Final(await SendAsync(client, file, cancellationToken, LockOf(open, 0UL)).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_ADMIN_REVOKED, "LOCK revoked while it was granted");
            await LockAsync(other, file, otherOpen, 0UL, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<(V41.stateid4 StateId, byte[] File)> OpenAsync(Nfs41WireTestClient client, uint deny, CancellationToken cancellationToken)
        {
            V41.COMPOUND4res result = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("file.txt", AccessBoth, deny, new byte[] { 7 }, false, V41.createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, V41.nfsstat4.NFS4_OK, "OPEN");
            return (result.resarray![2].opopen!.resok4!.stateid!, result.resarray[3].opgetfh!.resok4!.@object!.Value!);
        }

        private static V41.nfs_argop4 LockOf(V41.stateid4 open, ulong offset)
        {
            return Nfs41WireOps.LockNewOwner(V41.nfs_lock_type4.WRITE_LT, offset, 10UL, open, _LockOwner);
        }

        private static async Task<V41.stateid4> LockAsync(Nfs41WireTestClient client, byte[] file, V41.stateid4 open, ulong offset, CancellationToken cancellationToken)
        {
            V41.COMPOUND4res result = await SendAsync(client, file, cancellationToken, LockOf(open, offset)).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, V41.nfsstat4.NFS4_OK, "LOCK");
            return result.resarray![2].oplock!.resok4!.lock_stateid!;
        }

        private static Task<V41.COMPOUND4res> SendAsync(Nfs41WireTestClient client, byte[] file, CancellationToken cancellationToken, V41.nfs_argop4 operation)
        {
            return client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file), operation);
        }

        private static async Task<uint> FlagsAsync(Nfs41WireTestClient client, CancellationToken cancellationToken)
        {
            V41.COMPOUND4res result = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            return result.resarray![0].opsequence!.sr_resok4!.sr_status_flags;
        }

        private static async Task<V41.nfsstat4> TestAsync(Nfs41WireTestClient client, V41.stateid4 stateId, CancellationToken cancellationToken)
        {
            V41.COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.TestStateIds(stateId)).ConfigureAwait(false);
            return result.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes![0];
        }

        private static async Task<V41.nfsstat4> FreeAsync(Nfs41WireTestClient client, V41.stateid4 stateId, CancellationToken cancellationToken)
        {
            V41.COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.FreeStateId(stateId)).ConfigureAwait(false);
            return Nfs41WireTestClient.StatusOf(result.resarray![1]);
        }

        // ---------------------------------------------------------------- shared

        private static void ExpectRevoked(NfsStateRevocationResult result, int opens, int locks)
        {
            Expect(
                result.Opens == opens && result.Locks == locks && result.Delegations == 0 && result.Any == (opens + locks > 0),
                "Expected " + opens + " opens and " + locks + " locks revoked, got " + result.Opens + ", " + result.Locks + " and " + result.Delegations + " delegations.");
        }

        private static void Equal<T>(T actual, T expected, string what)
            where T : struct
        {
            Expect(EqualityComparer<T>.Default.Equals(actual, expected), "Expected " + expected + " for " + what + ", got " + actual + ".");
        }

        /// <summary>
        /// The store must know of a client's lock for as long as it is held, or the client could not reclaim it. A grace period
        /// shows what may be reclaimed.
        /// </summary>
        private static async Task ExpectLockRecordAsync(INfsStateStore store, NfsStateLock held, bool expected, CancellationToken cancellationToken)
        {
            NfsStateLockResult probe = await store.TestLockAsync(
                new NfsStateLock(held.FileKey, "probe|client", "probe", new NfsLockOwner("probe", new byte[] { 1 }, 0), held.Range, exclusive: true),
                NfsStateConflictScope.AllInstances,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
            Expect(probe.Granted != expected, expected ? "The store must hold the lock." : "The store must not hold the lock.");
            if (!expected)
            {
                return;
            }

            NfsGracePeriod grace = await store.BeginGraceAsync(
                new NfsGraceRequest(NfsGraceReason.InstanceFailed, new[] { held.InstanceId }, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)),
                cancellationToken).ConfigureAwait(false);
            string ownerKey = Convert.ToHexString(_LockOwner);
            string identity = "nfs4.1:" + Convert.ToHexString(Encoding.UTF8.GetBytes("revoked"));
            bool reclaimable = await store.HasReclaimableLockAsync(identity, ownerKey, held.FileKey, cancellationToken).ConfigureAwait(false);
            Expect(reclaimable, "The client must be able to reclaim the lock it took after the revocation.");
            await store.EndGraceAsync(grace.Generation, cancellationToken).ConfigureAwait(false);
        }

        private sealed class RevocationServer : IAsyncDisposable
        {
            private readonly HostHooksFixture _Fixture;
            private readonly OpenNfsServerApplication _Application;
            private readonly int _Port;

            private RevocationServer(HostHooksFixture fixture, OpenNfsServerApplication application, FaultInjectingNfsStateStore store, int port)
            {
                _Fixture = fixture;
                _Application = application;
                _Port = port;
                Store = store;
            }

            internal FaultInjectingNfsStateStore Store { get; }

            internal OpenNfsServer Server => _Fixture.Server;

            internal static async Task<RevocationServer> StartAsync(CancellationToken cancellationToken, bool reportRevokedState = true)
            {
                FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
                HostHooksFixture fixture = await HostHooksFixture.CreateAsync(
                    cancellationToken,
                    builder => builder.UseStateSettings(new NfsStateSettings { Store = store, InstanceId = "this-node", ReportRevokedState = reportRevokedState }).UseStateStoreLocking()).ConfigureAwait(false);
                int port = NfsSeamSupport.ReservePort();
                OpenNfsServerApplication application = new OpenNfsServerApplication(
                    fixture.Server,
                    new OpenNfsServerApplicationOptions
                    {
                        ListenerAddress = "127.0.0.1",
                        EnableNfsV3 = false,
                        EnableNfs40 = true,
                        EnableNfs41 = true,
                        EnableNfs42 = true,
                        UseSingleNfsPort = true,
                        SingleNfsPort = port,
                        MountPort = NfsSeamSupport.ReservePort(),
                        Nfs41GracePeriodSeconds = 0,
                    });
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
                return new RevocationServer(fixture, application, store, port);
            }

            internal async Task<Nfs41WireTestClient> ConnectAsync(string name, uint minorVersion, CancellationToken cancellationToken)
            {
                Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(_Port, cancellationToken).ConfigureAwait(false);
                client.MinorVersion = minorVersion;
                await client.EstablishAsync(name, cancellationToken).ConfigureAwait(false);
                return client;
            }

            /// <inheritdoc />
            public async ValueTask DisposeAsync()
            {
                await _Application.DisposeAsync().ConfigureAwait(false);
                await _Fixture.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
