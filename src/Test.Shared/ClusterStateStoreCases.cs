namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// Direct cases for <see cref="InMemoryNfsStateStore"/>, <see cref="NfsStateSettings"/>, and
    /// <see cref="NfsClusterGraceCoordinator"/>.
    /// </summary>
    internal static class ClusterStateStoreCases
    {
        private const string FileKey = "/|c:\\exports\\a.bin";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "StoreSplitsAndMergesOwnerRanges",
                    displayName: "In-memory store: unlocking the middle of an owner's range leaves both ends locked (POSIX semantics)",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: StoreSplitsAndMergesOwnerRangesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "StoreConflictScopes",
                    displayName: "In-memory store: OtherInstances ignores same-instance locks; AllInstances arbitrates them too",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: StoreConflictScopesAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "StoreRefusesConflictingDelegation",
                    displayName: "In-memory store: a delegation is refused when another instance holds conflicting opens, and a conflicting open on another instance requests recall",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: StoreRefusesConflictingDelegationAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "SettingsValidation",
                    displayName: "NfsStateSettings: the grace period defaults to five minutes and invalid values are rejected",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: SettingsValidationAsync),
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "CoordinatorExtendsAndCompletesGrace",
                    displayName: "NfsClusterGraceCoordinator: overlapping failures extend one grace period and grace can end when every client reclaimed",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: CoordinatorExtendsAndCompletesGraceAsync),
            };
        }

        private static NfsStateLock CreateLock(string instanceId, string caller, ulong offset, ulong length, bool exclusive)
        {
            return new NfsStateLock(
                FileKey,
                instanceId + "|" + caller,
                instanceId,
                new NfsLockOwner(caller, Encoding.UTF8.GetBytes(caller), 1),
                new NfsLockRange(offset, length),
                exclusive);
        }

        private static async Task StoreSplitsAndMergesOwnerRangesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            NfsStateLockResult granted = await store.TryAcquireLockAsync(CreateLock("a", "owner", 0UL, 100UL, true), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(granted.Granted && store.LockCount == 1, "The first lock should be granted.");

            await store.ReleaseLockAsync(CreateLock("a", "owner", 40UL, 20UL, true), cancellationToken).ConfigureAwait(false);
            Expect(store.LockCount == 2, "Releasing the middle must leave two pieces, found " + store.LockCount + ".");

            NfsStateLockResult middle = await store.TestLockAsync(CreateLock("b", "other", 45UL, 5UL, true), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(middle.Granted, "The released middle must be free.");
            NfsStateLockResult tail = await store.TestLockAsync(CreateLock("b", "other", 60UL, 1UL, false), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(!tail.Granted && tail.Conflict!.FirstByte == 60UL && tail.Conflict.LastByte == 99UL, "Byte 60 must still be held by the upper piece 60..99.");

            NfsStateLockResult downgrade = await store.TryAcquireLockAsync(CreateLock("a", "owner", 0UL, 0UL, false), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(downgrade.Granted && store.LockCount == 1, "A same-owner lock to end of file must replace the pieces, found " + store.LockCount + ".");
            NfsStateLockResult shared = await store.TryAcquireLockAsync(CreateLock("b", "other", 1000UL, 1UL, false), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(shared.Granted, "A shared lock is compatible with the downgraded shared lock.");
        }

        private static async Task StoreConflictScopesAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            _ = await store.TryAcquireLockAsync(CreateLock("a", "owner-1", 0UL, 10UL, true), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            NfsStateLockResult sameInstance = await store.TryAcquireLockAsync(CreateLock("a", "owner-2", 0UL, 10UL, true), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(sameInstance.Granted, "OtherInstances leaves same-instance conflicts to the host lock manager.");
            NfsStateLockResult allInstances = await store.TestLockAsync(CreateLock("a", "owner-3", 0UL, 10UL, true), NfsStateConflictScope.AllInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(!allInstances.Granted, "AllInstances must report a same-instance conflict.");
            NfsStateLockResult otherInstance = await store.TryAcquireLockAsync(CreateLock("b", "owner-4", 5UL, 1UL, false), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(!otherInstance.Granted && otherInstance.Conflict!.InstanceId == "a", "A lock from another instance must be denied and name the holder's instance.");
        }

        private static async Task StoreRefusesConflictingDelegationAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            NfsStateOpen writerOnB = new NfsStateOpen("b-open", FileKey, "b|c1", "owner", "b", 2U, 0U);
            Expect((await store.TryAddOpenAsync(writerOnB, NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false)).Succeeded, "The open should be recorded.");
            bool refused = !await store.TryAddDelegationAsync(new NfsStateDelegation("a-deleg", FileKey, "a|c2", "a", NfsDelegationKind.Read), now, cancellationToken).ConfigureAwait(false);
            Expect(refused, "A read delegation must be refused while another instance has a writer.");

            await store.RemoveOpenAsync("b-open", cancellationToken).ConfigureAwait(false);
            bool granted = await store.TryAddDelegationAsync(new NfsStateDelegation("a-deleg", FileKey, "a|c2", "a", NfsDelegationKind.Read), now, cancellationToken).ConfigureAwait(false);
            Expect(granted, "The delegation should be recorded once the writer closed.");

            NfsStateOpenResult reader = await store.TryAddOpenAsync(new NfsStateOpen("b-read", FileKey, "b|c1", "owner", "b", 1U, 0U), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(reader.Succeeded, "A reader on another instance does not conflict with a read delegation.");
            NfsStateOpenResult writer = await store.TryAddOpenAsync(new NfsStateOpen("b-write", FileKey, "b|c1", "owner-2", "b", 2U, 0U), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            Expect(writer.ConflictKind == NfsStateConflictKind.Delegation, "A writer on another instance must report the delegation conflict.");
            IReadOnlyList<NfsStateDelegation> recalls = await store.GetRecallRequestsAsync("a", cancellationToken).ConfigureAwait(false);
            Expect(recalls.Count == 1 && recalls[0].DelegationKey == "a-deleg", "The holding instance must see a recall request.");
        }

        private static Task SettingsValidationAsync(CancellationToken cancellationToken)
        {
            NfsStateSettings settings = new NfsStateSettings();
            Expect(settings.GracePeriod == TimeSpan.FromMinutes(5) && NfsStateSettings.DefaultGracePeriod == TimeSpan.FromMinutes(5), "The default grace period must stay five minutes.");
            Expect(settings.LockConflictScope == NfsStateConflictScope.OtherInstances, "The default lock conflict scope must be OtherInstances.");
            Expect(ReferenceEquals(settings.ResolvedStore, settings.ResolvedStore), "The default store must be created once per settings object.");
            ExpectThrows<ArgumentOutOfRangeException>(() => new NfsStateSettings { GracePeriod = TimeSpan.Zero }, "a zero grace period");
            ExpectThrows<ArgumentOutOfRangeException>(() => new NfsStateSettings { GracePeriod = TimeSpan.FromDays(2) }, "a grace period over one day");
            ExpectThrows<ArgumentException>(() => new NfsStateSettings { InstanceId = " " }, "a blank instance id");
            ExpectThrows<ArgumentException>(() => new NfsStateSettings { InstanceId = new string('x', NfsStateSettings.MaximumInstanceIdLength + 1) }, "an over-long instance id");
            return Task.CompletedTask;
        }

        private static async Task CoordinatorExtendsAndCompletesGraceAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            DateTimeOffset now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store, TimeSpan.FromMinutes(5), () => now);
            await store.UpsertClientAsync(new NfsStateClient("a|c1", "nfs4.0:01", "a", "nfs4.0", now.AddMinutes(10)), cancellationToken).ConfigureAwait(false);
            _ = await store.TryAddOpenAsync(new NfsStateOpen("o1", FileKey, "a|c1", "0A", "a", 1U, 0U), NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);

            NfsGracePeriod first = await coordinator.ReportInstanceFailedAsync("a", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(store.ClientCount == 0 && store.OpenCount == 0, "The failed instance's clients and opens must be removed.");
            Expect(await store.HasReclaimableOpenAsync("nfs4.0:01", "0A", FileKey, 1U, 0U, cancellationToken).ConfigureAwait(false), "The failed instance's open must be reclaimable.");

            now = now.AddMinutes(2);
            NfsGracePeriod second = await coordinator.ReportInstanceRestartedAsync("b", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(second.Generation > first.Generation && second.StartsUtc == first.StartsUtc && second.EndsUtc == now.AddMinutes(5) && second.InstanceIds.Count == 2, "An overlapping report must extend the active grace period.");

            int remaining = await coordinator.CompleteClientReclaimAsync("nfs4.0:01", endGraceWhenAllComplete: true, cancellationToken).ConfigureAwait(false);
            Expect(remaining == 0, "No identity should be left to reclaim.");
            Expect(!await coordinator.IsInGraceAsync(cancellationToken).ConfigureAwait(false), "Grace must end once every client completed reclaim.");
            Expect(!await store.HasReclaimableOpenAsync("nfs4.0:01", "0A", FileKey, 1U, 0U, cancellationToken).ConfigureAwait(false), "Reclaim records must be cleared when grace ends.");
        }

        private static void ExpectThrows<TException>(Action action, string what)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException("Expected " + typeof(TException).Name + " for " + what + ".");
        }
    }
}
