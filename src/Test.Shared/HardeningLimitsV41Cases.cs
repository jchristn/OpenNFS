namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 state bounds (NfsStateLimits) over the wire: each case drives the server past one bound, checks the error
    /// RFC 8881 allows for the operation, and checks that the server keeps serving. Also lease-expiry reclamation.
    /// </summary>
    internal static class HardeningLimitsV41Cases
    {
        private const string SuiteId = "HardeningLimitSuites";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Case("V41ClientLimitGetsDelay", "NFSv4.1 EXCHANGE_ID past MaximumClients with every record confirmed gets NFS4ERR_DELAY (RFC 8881 18.35, 15.1.1.3) and existing sessions keep working", ClientLimitAsync),
                Case("V41ClientLimitEvictsOldestUnconfirmed", "NFSv4.1 EXCHANGE_ID at MaximumClients replaces the oldest unconfirmed record, whose CREATE_SESSION then gets NFS4ERR_STALE_CLIENTID", UnconfirmedEvictionAsync),
                Case("V41SessionLimitGetsNoSpace", "CREATE_SESSION past MaximumSessionsPerClient gets NFS4ERR_NOSPC (RFC 8881 18.36.4) and the existing session keeps working", SessionLimitAsync),
                Case("V41SlotLimitNegotiatesDown", "CREATE_SESSION lowers ca_maxrequests to MaximumSlotsPerSession (RFC 8881 18.36.3) and SEQUENCE on a higher slot gets NFS4ERR_BADSLOT", SlotLimitAsync),
                Case("V41ReplyCacheBudgetGetsNoSpace", "CREATE_SESSION that cannot reserve one slot of reply cache within MaximumSessionReplyCacheBytes gets NFS4ERR_NOSPC, and DESTROY_SESSION returns the reservation", ReplyCacheBudgetAsync),
                Case("V41ConnectionLimitGetsDelay", "BIND_CONN_TO_SESSION past MaximumConnectionsPerSession gets NFS4ERR_DELAY (RFC 8881 18.34) while the session is still served on that connection", ConnectionLimitAsync),
                Case("V41OpenLimitGetsNoSpaceBeforeCreate", "NFSv4.1 OPEN past MaximumOpensPerClient gets NFS4ERR_NOSPC (RFC 8881 18.16) without creating the file, and another client can still open", OpenLimitAsync),
                Case("V41OpenOwnerLimitReleasesIdleOwners", "NFSv4.1 OPEN by a new open-owner past MaximumOpenOwnersPerClient gets NFS4ERR_NOSPC until an owner closes its last open", OpenOwnerLimitAsync),
                Case("V41LockOwnerLimitGetsDelay", "NFSv4.1 LOCK by a new lock-owner past MaximumLockOwnersPerClient gets NFS4ERR_DELAY (RFC 8881 18.10, 15.1.1.3), not NFS4ERR_DENIED", LockOwnerLimitAsync),
                Case("V41LockRangeLimitGetsDelay", "NFSv4.1 LOCK leaving a lock-owner more than MaximumLockRangesPerOwner ranges gets NFS4ERR_DELAY; adjacent ranges merge and stay within the bound", LockRangeLimitAsync),
                Case("V41LeaseExpiryReapsAllState", "Expired NFSv4.1 clients lose client records, sessions, slot caches, reply-cache reservations, owners, opens, and locks, and the client record is collectable", LeaseExpiryReapsAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: execute);
        }

        private static byte[] NewVerifier()
        {
            return Guid.NewGuid().ToByteArray().AsSpan(0, 8).ToArray();
        }

        private static async Task<COMPOUND4res> RawExchangeIdAsync(Nfs41WireTestClient client, string owner, CancellationToken cancellationToken)
        {
            return await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(Encoding.UTF8.GetBytes(owner), NewVerifier(), 0) }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExpectSequenceOkAsync(Nfs41WireTestClient client, string label, CancellationToken cancellationToken)
        {
            Nfs41WireAssert.Compound(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh()).ConfigureAwait(false), nfsstat4.NFS4_OK, label);
        }

        private static async Task ClientLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumClients = 2 });
            await using Nfs41WireTestClient first = await fixture.ConnectAsync("v41-limit-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient second = await fixture.ConnectAsync("v41-limit-2", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient third = await Nfs41WireTestClient.ConnectAsync(fixture.Server.Port, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(await RawExchangeIdAsync(third, "v41-limit-3", cancellationToken).ConfigureAwait(false), 0, nfsstat4.NFS4ERR_DELAY, "EXCHANGE_ID past MaximumClients");
            await ExpectSequenceOkAsync(first, "SEQUENCE of the first client at the bound", cancellationToken).ConfigureAwait(false);
            await ExpectSequenceOkAsync(second, "SEQUENCE of the second client at the bound", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(fixture.Server.Services.State.ClientCount == 2, "The refused EXCHANGE_ID must not add a client record.");
        }

        private static async Task UnconfirmedEvictionAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumClients = 2 });
            await using Nfs41WireTestClient confirmed = await fixture.ConnectAsync("v41-evict-confirmed", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient pending = await Nfs41WireTestClient.ConnectAsync(fixture.Server.Port, cancellationToken).ConfigureAwait(false);
            await pending.ExchangeIdAsync(Encoding.UTF8.GetBytes("v41-evict-pending"), NewVerifier(), 0, cancellationToken).ConfigureAwait(false);
            fixture.Server.Clock.Advance(TimeSpan.FromSeconds(1));
            await using Nfs41WireTestClient newcomer = await fixture.ConnectAsync("v41-evict-newcomer", cancellationToken).ConfigureAwait(false);

            COMPOUND4res stale = await pending.SendAsync(new[] { Nfs41WireOps.CreateSession(pending.ClientId, pending.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(stale, 0, nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION of the replaced unconfirmed record");
            await ExpectSequenceOkAsync(confirmed, "SEQUENCE of the confirmed client", cancellationToken).ConfigureAwait(false);
            await ExpectSequenceOkAsync(newcomer, "SEQUENCE of the newcomer", cancellationToken).ConfigureAwait(false);
        }

        private static async Task SessionLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumSessionsPerClient = 1 });
            await using Nfs41WireTestClient client = await fixture.ConnectAsync("v41-session-limit", cancellationToken).ConfigureAwait(false);
            COMPOUND4res second = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(second, 0, nfsstat4.NFS4ERR_NOSPC, "CREATE_SESSION past MaximumSessionsPerClient");
            Nfs41WireAssert.True(fixture.Server.Services.State.SessionCount == 1, "The refused CREATE_SESSION must not add a session.");
            await ExpectSequenceOkAsync(client, "SEQUENCE on the existing session", cancellationToken).ConfigureAwait(false);
        }

        private static async Task SlotLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumSlotsPerSession = 2 });
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(fixture.Server.Port, cancellationToken).ConfigureAwait(false);
            await client.ExchangeIdAsync(Encoding.UTF8.GetBytes("v41-slot-limit"), NewVerifier(), 0, cancellationToken).ConfigureAwait(false);
            CREATE_SESSION4resok session = await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            uint granted = session.csr_fore_chan_attrs!.ca_maxrequests!.Value;
            Nfs41WireAssert.True(granted == 2U, "CREATE_SESSION asked for 4 slots and must be granted MaximumSlotsPerSession (2), not " + granted + ".");

            COMPOUND4res badSlot = await client.SendAsync(new[] { client.NextSequence(2, false) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(badSlot, 0, nfsstat4.NFS4ERR_BADSLOT, "SEQUENCE on slot 2 of a two-slot session");
            client.SetSlotSequence(2, 0);
            Nfs41WireAssert.Compound(await client.SendAsync(new[] { client.NextSequence(1, false), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "SEQUENCE on slot 1");
        }

        private static async Task ReplyCacheBudgetAsync(CancellationToken cancellationToken)
        {
            // Each test session asks for 4 slots of 8192 cached bytes: two fit in 64 KiB, the third gets none.
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumSessionReplyCacheBytes = NfsStateLimits.MinimumSessionReplyCacheBytes });
            await using Nfs41WireTestClient first = await fixture.ConnectAsync("v41-cache-1", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient second = await fixture.ConnectAsync("v41-cache-2", cancellationToken).ConfigureAwait(false);
            Nfs41StateManager state = fixture.Server.Services.State;
            Nfs41WireAssert.True(state.ReplyCacheReservedBytes == 65536L, "Two sessions of 4 x 8 KiB must reserve 64 KiB, not " + state.ReplyCacheReservedBytes + ".");

            await using Nfs41WireTestClient third = await Nfs41WireTestClient.ConnectAsync(fixture.Server.Port, cancellationToken).ConfigureAwait(false);
            await third.ExchangeIdAsync(Encoding.UTF8.GetBytes("v41-cache-3"), NewVerifier(), 0, cancellationToken).ConfigureAwait(false);
            COMPOUND4res refused = await third.SendAsync(new[] { Nfs41WireOps.CreateSession(third.ClientId, third.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(refused, 0, nfsstat4.NFS4ERR_NOSPC, "CREATE_SESSION with no reply-cache budget left");
            await ExpectSequenceOkAsync(first, "SEQUENCE of a session holding the budget", cancellationToken).ConfigureAwait(false);

            Nfs41WireAssert.Compound(await first.SendAsync(new[] { Nfs41WireOps.DestroySession(first.SessionId) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "DESTROY_SESSION");
            Nfs41WireAssert.True(state.ReplyCacheReservedBytes == 32768L, "DESTROY_SESSION must return its reservation; " + state.ReplyCacheReservedBytes + " bytes remain reserved.");
            COMPOUND4res accepted = await third.SendAsync(new[] { Nfs41WireOps.CreateSession(third.ClientId, third.CreateSessionSequence + 1U, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(accepted, 0, nfsstat4.NFS4_OK, "CREATE_SESSION after the budget was returned");
        }

        private static async Task ConnectionLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumConnectionsPerSession = 1 });
            Nfs41WireTestClient first = await fixture.ConnectAsync("v41-conn-limit", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient extra = await Nfs41WireTestClient.ConnectAsync(fixture.Server.Port, cancellationToken).ConfigureAwait(false);
            try
            {
                COMPOUND4res refused = await extra.SendAsync(new[] { Nfs41WireOps.BindConnection(first.SessionId, channel_dir_from_client4.CDFC4_FORE) }, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Status(refused, 0, nfsstat4.NFS4ERR_DELAY, "BIND_CONN_TO_SESSION past MaximumConnectionsPerSession");

                // SEQUENCE on the unbound connection is still served; it just does not bind the connection.
                COMPOUND4res served = await extra.SendAsync(new[] { Nfs41WireOps.Sequence(first.SessionId, 1, 1, false), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Compound(served, nfsstat4.NFS4_OK, "SEQUENCE on a connection past the bound");
                await ExpectSequenceOkAsync(first, "SEQUENCE on the bound connection", cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await first.DisposeAsync().ConfigureAwait(false);
            }

            // Once the bound connection closes, the slot it held is free for another connection.
            DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
            while (true)
            {
                COMPOUND4res retry = await extra.SendAsync(new[] { Nfs41WireOps.BindConnection(first.SessionId, channel_dir_from_client4.CDFC4_FORE) }, cancellationToken).ConfigureAwait(false);
                if (Nfs41WireTestClient.StatusOf(retry.resarray![0]) == nfsstat4.NFS4_OK)
                {
                    break;
                }

                if (DateTimeOffset.UtcNow > deadline)
                {
                    throw new InvalidOperationException("Expected BIND_CONN_TO_SESSION to succeed after the bound connection closed; last status " + retry.status + ".");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task OpenLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumOpensPerClient = 2 });
            await using Nfs41WireTestClient client = await fixture.ConnectAsync("v41-open-limit", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(await HardeningLimitsV41Fixture.OpenAsync(client, "one.txt", 1, true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "first OPEN");
            Nfs41WireAssert.Compound(await HardeningLimitsV41Fixture.OpenAsync(client, "two.txt", 1, true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "second OPEN");
            COMPOUND4res refused = await HardeningLimitsV41Fixture.OpenAsync(client, "three.txt", 1, true, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(refused, nfsstat4.NFS4ERR_NOSPC, "OPEN past MaximumOpensPerClient");
            Nfs41WireAssert.True(!File.Exists(Path.Combine(fixture.ExportDirectory, "three.txt")), "A refused OPEN must not create the file.");

            // Re-opening a file the owner already has open upgrades its stateid and allocates nothing.
            Nfs41WireAssert.Compound(await HardeningLimitsV41Fixture.OpenAsync(client, "one.txt", 1, false, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN upgrade at the bound");

            await using Nfs41WireTestClient other = await fixture.ConnectAsync("v41-open-limit-other", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(await HardeningLimitsV41Fixture.OpenAsync(other, "three.txt", 1, true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN by another client");
        }

        private static async Task OpenOwnerLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumOpenOwnersPerClient = 1 });
            await using Nfs41WireTestClient client = await fixture.ConnectAsync("v41-owner-limit", cancellationToken).ConfigureAwait(false);
            COMPOUND4res first = await HardeningLimitsV41Fixture.OpenAsync(client, "one.txt", 1, true, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(first, nfsstat4.NFS4_OK, "OPEN by owner 1");
            Nfs41WireAssert.Final(await HardeningLimitsV41Fixture.OpenAsync(client, "two.txt", 2, true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOSPC, "OPEN by owner 2 past MaximumOpenOwnersPerClient");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(HardeningLimitsV41Fixture.OpenHandle(first)), Nfs41WireOps.Close(HardeningLimitsV41Fixture.OpenStateId(first))).ConfigureAwait(false);
            Nfs41WireAssert.Compound(closed, nfsstat4.NFS4_OK, "CLOSE of owner 1's open");
            Nfs41WireAssert.Compound(await HardeningLimitsV41Fixture.OpenAsync(client, "two.txt", 2, true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN by owner 2 once owner 1 is idle");
        }

        private static async Task LockOwnerLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumLockOwnersPerClient = 1 });
            await using Nfs41WireTestClient client = await fixture.ConnectAsync("v41-lock-owner-limit", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await HardeningLimitsV41Fixture.OpenAsync(client, "locks.txt", 1, true, cancellationToken).ConfigureAwait(false);
            byte[] handle = HardeningLimitsV41Fixture.OpenHandle(opened);
            stateid4 openStateId = HardeningLimitsV41Fixture.OpenStateId(opened);
            Nfs41WireAssert.Compound(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, openStateId, new byte[] { 0xA1 })).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK by lock-owner 1");
            COMPOUND4res refused = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 100, 10, openStateId, new byte[] { 0xB2 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(refused, nfsstat4.NFS4ERR_DELAY, "LOCK by lock-owner 2 past MaximumLockOwnersPerClient");

            await using Nfs41WireTestClient other = await fixture.ConnectAsync("v41-lock-owner-other", cancellationToken).ConfigureAwait(false);
            COMPOUND4res otherOpen = await HardeningLimitsV41Fixture.OpenAsync(other, "locks.txt", 1, false, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(await other.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 100, 10, HardeningLimitsV41Fixture.OpenStateId(otherOpen), new byte[] { 0xC3 })).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK by another client over the refused range");
        }

        private static async Task LockRangeLimitAsync(CancellationToken cancellationToken)
        {
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits { MaximumLockRangesPerOwner = 2 });
            await using Nfs41WireTestClient client = await fixture.ConnectAsync("v41-range-limit", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await HardeningLimitsV41Fixture.OpenAsync(client, "ranges.txt", 1, true, cancellationToken).ConfigureAwait(false);
            byte[] handle = HardeningLimitsV41Fixture.OpenHandle(opened);
            COMPOUND4res first = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 1, HardeningLimitsV41Fixture.OpenStateId(opened), new byte[] { 0xA1 })).ConfigureAwait(false);
            Nfs41WireAssert.Compound(first, nfsstat4.NFS4_OK, "LOCK of range 0");
            stateid4 lockStateId = first.resarray![2].oplock!.resok4!.lock_stateid!;
            COMPOUND4res second = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 10, 1, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(second, nfsstat4.NFS4_OK, "LOCK of range 10");
            lockStateId = second.resarray![2].oplock!.resok4!.lock_stateid!;
            COMPOUND4res refused = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 20, 1, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(refused, nfsstat4.NFS4ERR_DELAY, "LOCK of a third range past MaximumLockRangesPerOwner");
            COMPOUND4res merged = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 1, 9, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(merged, nfsstat4.NFS4_OK, "LOCK of 1-9, which merges 0 and 10 into one range");
            lockStateId = merged.resarray![2].oplock!.resok4!.lock_stateid!;
            Nfs41WireAssert.Compound(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 20, 1, lockStateId)).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK of range 20 after the merge");
        }

        private static async Task LeaseExpiryReapsAsync(CancellationToken cancellationToken)
        {
            const int ClientCount = 12;
            await using HardeningLimitsV41Fixture fixture = HardeningLimitsV41Fixture.Start(new NfsStateLimits());
            Nfs41StateManager state = fixture.Server.Services.State;
            List<Nfs41WireTestClient> clients = new List<Nfs41WireTestClient>();
            try
            {
                for (int index = 0; index < ClientCount; index++)
                {
                    Nfs41WireTestClient client = await fixture.ConnectAsync("v41-reap-" + index, cancellationToken).ConfigureAwait(false);
                    clients.Add(client);
                    COMPOUND4res opened = await HardeningLimitsV41Fixture.OpenAsync(client, "reap-" + index + ".txt", 1, true, cancellationToken).ConfigureAwait(false);
                    Nfs41WireAssert.Compound(opened, nfsstat4.NFS4_OK, "OPEN of client " + index);
                    COMPOUND4res locked = await client.SendInSessionAsync(
                        cancellationToken,
                        Nfs41WireOps.PutFh(HardeningLimitsV41Fixture.OpenHandle(opened)),
                        Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, HardeningLimitsV41Fixture.OpenStateId(opened), new byte[] { 0xA1 })).ConfigureAwait(false);
                    Nfs41WireAssert.Compound(locked, nfsstat4.NFS4_OK, "LOCK of client " + index);

                    // A cached reply in the slot table, which must go with the session.
                    Nfs41WireAssert.Compound(await client.SendAsync(new[] { client.NextSequence(0, true), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "cached SEQUENCE of client " + index);
                }

                if (state.ClientCount != ClientCount || state.StateCount == 0 || state.ReplyCacheReservedBytes == 0L)
                {
                    throw new InvalidOperationException("Expected every client to hold state before the leases ran out.");
                }

                WeakReference reference = CaptureClientRecord(state, clients[0].ClientId);
                fixture.Server.Clock.Advance(TimeSpan.FromSeconds(200));

                // Any new client's CREATE_SESSION reaps expired clients (RFC 8881 18.35.4), as the periodic sweep does.
                await using Nfs41WireTestClient probe = await fixture.ConnectAsync("v41-reap-probe", cancellationToken).ConfigureAwait(false);
                long probeReservation = 4L * 8192L;
                Nfs41WireAssert.True(state.ClientCount == 1, "Only the probe client may remain; " + state.ClientCount + " clients remain.");
                Nfs41WireAssert.True(state.SessionCount == 1, "Only the probe session may remain; " + state.SessionCount + " sessions remain.");
                Nfs41WireAssert.True(state.StateCount == 0, state.StateCount + " stateids remain after expiry.");
                Nfs41WireAssert.True(state.OwnerCount == 0, state.OwnerCount + " owners remain after expiry.");
                Nfs41WireAssert.True(state.IndexedFileCount == 0, state.IndexedFileCount + " files remain in the open and lock indexes after expiry.");
                Nfs41WireAssert.True(state.ReplyCacheReservedBytes == probeReservation, state.ReplyCacheReservedBytes + " reply-cache bytes remain reserved; only the probe's " + probeReservation + " may.");

                for (int attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                }

                Nfs41WireAssert.True(!reference.IsAlive, "The reaped NFSv4.1 client record must be collectable.");

                COMPOUND4res reopened = await HardeningLimitsV41Fixture.OpenAsync(probe, "reap-0.txt", 1, false, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Compound(reopened, nfsstat4.NFS4_OK, "OPEN by the probe");
                COMPOUND4res relocked = await probe.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutFh(HardeningLimitsV41Fixture.OpenHandle(reopened)),
                    Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, HardeningLimitsV41Fixture.OpenStateId(reopened), new byte[] { 0xB2 })).ConfigureAwait(false);
                Nfs41WireAssert.Compound(relocked, nfsstat4.NFS4_OK, "LOCK of the range the expired client held");
            }
            finally
            {
                for (int index = 0; index < clients.Count; index++)
                {
                    await clients[index].DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CaptureClientRecord(Nfs41StateManager state, ulong clientId)
        {
            if (!state.TryGetClient(clientId, out Nfs41ClientRecord? record) || record is null)
            {
                throw new InvalidOperationException("Expected the client record to exist before expiry.");
            }

            return new WeakReference(record);
        }
    }
}
