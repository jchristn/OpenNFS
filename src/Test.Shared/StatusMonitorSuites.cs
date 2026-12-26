namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Nsm;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal.StatusMonitor;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// Suites for NSM (X/Open XNFS Chapter 11): NFSv3 clients that hold locks are recorded, told to reclaim after a server
    /// failure, and released when they restart; and for what NLM answers when the host fails a call.
    /// </summary>
    public static class StatusMonitorSuites
    {
        private const string SuiteId = "StatusMonitorSuites";

        /// <summary>
        /// Creates the status monitor suite catalog.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                Case("LockRecordsClient", "NLM v4 LOCK records the client's address, the server address it used and its NSM state; TEST, UNLOCK and NM_LOCK record nothing", LockRecordsClientAsync),
                Case("LockRefusedWhenClientCannotBeRecorded", "NLM v4 LOCK gets LCK_DENIED_NOLOCKS when the store cannot record the client", LockRefusedWhenClientCannotBeRecordedAsync),
                Case("NotifierTellsClientsOfFailedInstance", "A second process begins grace and sends SM_NOTIFY with the address the client knows and an odd, new state", NotifierTellsClientsOfFailedInstanceAsync),
                Case("NotifierRetriesUntilAnswered", "SM_NOTIFY is sent again until the client answers", NotifierRetriesUntilAnsweredAsync),
                Case("NotifierGivesUp", "SM_NOTIFY to a client without a status monitor is given up after the retry duration, and a cancelled send stays pending", NotifierGivesUpAsync),
                Case("NewLocksDuringNotificationStayRecorded", "A client that locks again while its notification is pending is recorded again and told about the next failure", NewLocksDuringNotificationStayRecordedAsync),
                Case("RestartedClientIsReleased", "SM_NOTIFY from a client releases its locks through every instance; another address, an unknown name and a repeated notification release nothing", RestartedClientIsReleasedAsync),
                Case("LocalProceduresRefusedFromElsewhere", "SM_MON fails and SM_SIMU_CRASH does nothing for a caller on another host", LocalProceduresRefusedFromElsewhereAsync),
                Case("ApplicationServesNsmOverUdp", "EnableNsmUdp serves NSM over UDP on the port of the TCP listener, and EnableRpcBind says where", ApplicationServesNsmOverUdpAsync),
                Case("HostFailuresGetNlmStatus", "Host exceptions during NLM calls get an NLM status: try again later, not permitted, I/O error on LOCK and on UNLOCK", HostFailuresGetNlmStatusAsync),
                Case("ReclaimPolicy", "NfsNlmReclaimPolicy refuses reclaims outside grace, and reclaims of another client's lock", ReclaimPolicyAsync),
                Case("ReclaimCompleteWaitsForNlmClients", "A finished NFSv4.1 client does not end grace while an NLM client may still reclaim", ReclaimCompleteWaitsForNlmClientsAsync),
                Case("FreeAllFromElsewhere", "FREE_ALL from another address than the client locked from releases nothing, and the store can read the caller", FreeAllFromElsewhereAsync),
                Case("StateStoreLocking", "UseStateStoreLocking serves NLM without a host lock manager: conflicts on one instance and between two, with NFSv4.0, and unlock", StateStoreLockingAsync),
            };
            return new TestSuiteDescriptor(suiteId: SuiteId, displayName: "NSM Status Monitor", cases: cases);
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

        private static async Task<OpenNfsNlmV4Status> LockAsync(
            ClusterStateNode node,
            string caller,
            string clientAddress,
            CancellationToken cancellationToken,
            int state = 3,
            bool reclaim = false,
            uint procedure = (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK,
            ulong offset = 0UL)
        {
            RpcMessageEnvelope call = NlmSuiteSupport.CreateCall(
                0x7C000001,
                procedure,
                NlmSuiteSupport.CreateLockArguments(
                    new byte[] { 0x01 },
                    node.NotesHandle.ToArray(),
                    Encoding.UTF8.GetBytes(caller + "-oh"),
                    caller,
                    7,
                    offset,
                    10UL,
                    block: false,
                    exclusive: true,
                    reclaim: reclaim,
                    state: state));
            RpcMessageEnvelope reply = await node.NlmService.DispatchAsync(From(call, clientAddress), cancellationToken).ConfigureAwait(false);
            return new OpenNfsClientBuilder().Build().Locks.ReadLockV4Result(RpcMessageCodec.Encode(reply)).Status;
        }

        private static RpcMessageEnvelope From(RpcMessageEnvelope call, string clientAddress)
        {
            RpcConnectionInfo connection = new RpcConnectionInfo(
                RpcTransportProtocol.Tcp,
                new IPEndPoint(IPAddress.Parse(clientAddress), 701),
                new IPEndPoint(IPAddress.Parse("192.0.2.100"), 4045));
            return new RpcMessageEnvelope(call.Header, call.ProcedurePayload, clientAddress, connection);
        }

        private static async Task<accept_stat?> NotifyAsync(NsmService service, string name, int state, string clientAddress, CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            new stat_chge { mon_name = name, state = state }.WriteTo(writer);
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(0x7C000002, 100024U, 1U, 6U, procedurePayload: writer.ToArray());
            RpcMessageEnvelope reply = await service.DispatchAsync(From(call, clientAddress), cancellationToken).ConfigureAwait(false);
            return reply.Header.body?.rbody?.areply?.reply_data?.stat;
        }

        private static NfsStatusNotifierSettings Settings(StatusMonitorFakeClient client, params string[] serverNames)
        {
            return new NfsStatusNotifierSettings
            {
                RpcBindPort = client.RpcBindPort,
                ServerNames = serverNames,
                AttemptTimeout = TimeSpan.FromMilliseconds(300),
                FirstRetryDelay = TimeSpan.FromMilliseconds(50),
                MaximumRetryDelay = TimeSpan.FromMilliseconds(100),
            };
        }

        private static async Task LockRecordsClientAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            _ = await NlmTestAsync(node, 1, "host-a", 7, 0UL, 1UL, exclusive: true, cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(node, "host-n", "192.0.2.9", cancellationToken, procedure: (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_NM_LOCK, offset: 500UL).ConfigureAwait(false);
            Expect((await store.GetMonitoredClientsAsync(null, cancellationToken).ConfigureAwait(false)).Count == 0, "TEST and NM_LOCK must not record a client.");

            Expect(await LockAsync(node, "host-a", "::ffff:192.0.2.1", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The lock should be granted.");
            IReadOnlyList<NfsStateMonitoredClient> clients = await store.GetMonitoredClientsAsync("host-a", cancellationToken).ConfigureAwait(false);
            Expect(clients.Count == 1, "The client must be recorded once, found " + clients.Count + ".");
            NfsStateMonitoredClient client = clients[0];
            Expect(
                client.InstanceId == "node-1" && client.ClientAddress == "192.0.2.1" && client.ServerAddress == "192.0.2.100" && client.ClientState == 3,
                "Unexpected record: " + client.InstanceId + " " + client.ClientAddress + " " + client.ServerAddress + " " + client.ClientState + ".");
        }

        private static async Task LockRefusedWhenClientCannotBeRecordedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore inner = new InMemoryNfsStateStore();
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(inner) { FailMonitoredClients = true };
            ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            OpenNfsNlmV4Status refused = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
            Expect(refused == OpenNfsNlmV4Status.DeniedNoLocks, "The lock must get LCK_DENIED_NOLOCKS, got " + refused + ".");
            Expect(inner.LockCount == 0, "No lock may be left behind.");
            store.FailMonitoredClients = false;
            Expect(await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The next lock should be granted.");
        }

        private static async Task NotifierTellsClientsOfFailedInstanceAsync(CancellationToken cancellationToken)
        {
            await using StatusMonitorFakeClient fake = new StatusMonitorFakeClient();
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode failed = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode survivor = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            Expect(await LockAsync(failed, "host-a", "127.0.0.1", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "Setup lock.");
            Expect(await LockAsync(survivor, "host-b", "127.0.0.1", cancellationToken, offset: 100UL).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "Setup lock.");

            // What another process does: it knows the store and the failed instance's name, nothing else.
            _ = await new NfsClusterGraceCoordinator(store).ReportInstanceFailedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            IReadOnlyList<NfsStatusNotificationResult> results = await new NfsStatusNotifier(store, Settings(fake, "nfs.example")).SendPendingAsync(cancellationToken).ConfigureAwait(false);
            Expect(results.Count == 1 && results[0].Delivered && results[0].Notification.Client.ClientName == "host-a", "Only the client of node-1 is to be told.");
            Expect(fake.Notifications.Count == 2, "One call per server name expected, got " + fake.Notifications.Count + ".");
            Expect(fake.Notifications[0].mon_name == "192.0.2.100" && fake.Notifications[1].mon_name == "nfs.example", "The address the client used must come first.");
            int first = fake.Notifications[0].state;
            Expect(first > 0 && first % 2 == 1 && fake.Notifications[1].state == first, "The state must be odd and the same for every name, got " + first + ".");
            Expect((await store.GetClientNotificationsAsync(cancellationToken).ConfigureAwait(false)).Count == 0, "A delivered notification must not stay pending.");

            // The client reclaims through the survivor, which then fails too.
            Expect(await LockAsync(survivor, "host-a", "127.0.0.1", cancellationToken, reclaim: true).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The reclaim should be granted.");
            results = await new NfsStatusNotifier(store, Settings(fake)).NotifyClientsOfAsync(new[] { "node-2" }, cancellationToken).ConfigureAwait(false);
            Expect(results.Count == 2, "Both clients of node-2 are to be told, got " + results.Count + ".");
            Expect(results[0].Notification.State % 2 == 1 && results[0].Notification.State != first, "A client ignores a state number it saw before.");
        }

        private static async Task NotifierRetriesUntilAnsweredAsync(CancellationToken cancellationToken)
        {
            await using StatusMonitorFakeClient fake = new StatusMonitorFakeClient(callsToDrop: 2);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await store.UpsertMonitoredClientAsync(new NfsStateMonitoredClient("node-1", "host-a", "127.0.0.1", null, 1, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
            IReadOnlyList<NfsStatusNotificationResult> results = await new NfsStatusNotifier(store, Settings(fake, "nfs.example")).NotifyClientsOfAsync(new[] { "node-1" }, cancellationToken).ConfigureAwait(false);
            Expect(results.Count == 1 && results[0].Delivered && results[0].Attempts == 3, "Delivery on the third attempt expected, got " + results[0].Attempts + ".");
            Expect(fake.Notifications.Count == 1 && fake.Notifications[0].mon_name == "nfs.example", "One notification expected.");
        }

        private static async Task NotifierGivesUpAsync(CancellationToken cancellationToken)
        {
            await using StatusMonitorFakeClient fake = new StatusMonitorFakeClient(registered: false);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await store.UpsertMonitoredClientAsync(new NfsStateMonitoredClient("node-1", "host-a", "127.0.0.1", "192.0.2.100", 1, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
            using (CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                stop.CancelAfter(TimeSpan.FromMilliseconds(400));
                try
                {
                    _ = await new NfsStatusNotifier(store, Settings(fake)).NotifyClientsOfAsync(new[] { "node-1" }, stop.Token).ConfigureAwait(false);
                    throw new InvalidOperationException("The send should have been cancelled.");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                }
            }

            Expect((await store.GetClientNotificationsAsync(cancellationToken).ConfigureAwait(false)).Count == 1, "A cancelled send must stay pending for another process.");
            NfsStatusNotifierSettings settings = Settings(fake);
            DateTimeOffset later = DateTimeOffset.UtcNow + settings.RetryDuration;
            IReadOnlyList<NfsStatusNotificationResult> results = await new NfsStatusNotifier(store, settings, () => later).SendPendingAsync(cancellationToken).ConfigureAwait(false);
            Expect(results.Count == 1 && !results[0].Delivered && results[0].LastError is not null, "The notification should be given up with a reason.");
            Expect((await store.GetClientNotificationsAsync(cancellationToken).ConfigureAwait(false)).Count == 0, "A notification given up must not stay pending.");
        }

        private static async Task NewLocksDuringNotificationStayRecordedAsync(CancellationToken cancellationToken)
        {
            await using StatusMonitorFakeClient fake = new StatusMonitorFakeClient();
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(node, "host-a", "127.0.0.1", cancellationToken).ConfigureAwait(false);
            _ = await new NfsClusterGraceCoordinator(store).ReportInstanceRestartedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(await LockAsync(node, "host-a", "127.0.0.1", cancellationToken, reclaim: true).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The reclaim should be granted.");
            _ = await new NfsStatusNotifier(store, Settings(fake)).SendPendingAsync(cancellationToken).ConfigureAwait(false);
            Expect((await store.GetMonitoredClientsAsync("host-a", cancellationToken).ConfigureAwait(false)).Count == 1, "The reclaimed lock needs a record of its own.");
        }

        private static async Task RestartedClientIsReleasedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(node1, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(node2, "host-a", "192.0.2.1", cancellationToken, offset: 100UL).ConfigureAwait(false);
            _ = await LockAsync(node1, "host-b", "192.0.2.2", cancellationToken, offset: 200UL).ConfigureAwait(false);
            Expect(store.LockCount == 3, "Three locks expected, found " + store.LockCount + ".");

            NsmService monitor = new NsmService(lockManager: node1.NlmService);
            Expect(await NotifyAsync(monitor, "host-a", 5, "192.0.2.2", cancellationToken).ConfigureAwait(false) == accept_stat.SUCCESS, "SM_NOTIFY returns void.");
            Expect(store.LockCount == 3, "A notification from another address must release nothing.");
            _ = await NotifyAsync(monitor, "host-x", 5, "192.0.2.1", cancellationToken).ConfigureAwait(false);
            Expect(store.LockCount == 3, "A notification with an unknown name must release nothing.");
            _ = await NotifyAsync(monitor, "host-a", 5, "192.0.2.1", cancellationToken).ConfigureAwait(false);
            Expect(store.LockCount == 1, "The locks of the restarted client must be gone from both instances, found " + store.LockCount + ".");
            Expect(await LockAsync(node1, "host-c", "192.0.2.3", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The host's lock must be released too.");

            // The client is up again with state 5 and locks; its status monitor then repeats the notification.
            _ = await LockAsync(node1, "host-a", "192.0.2.1", cancellationToken, state: 5, offset: 300UL).ConfigureAwait(false);
            int before = store.LockCount;
            _ = await NotifyAsync(monitor, "host-a", 5, "192.0.2.1", cancellationToken).ConfigureAwait(false);
            Expect(store.LockCount == before, "A repeated notification must not release the new locks.");
        }

        private static async Task LocalProceduresRefusedFromElsewhereAsync(CancellationToken cancellationToken)
        {
            NsmRecoveryCoordinator coordinator = new NsmRecoveryCoordinator();
            NsmService service = new NsmService(coordinator);
            RpcMessageEnvelope crash = RpcMessageFactory.CreateCall(1, 100024U, 1U, 5U);
            _ = await service.DispatchAsync(From(crash, "192.0.2.1"), cancellationToken).ConfigureAwait(false);
            Expect(!coordinator.IsGracePeriodActive(), "SM_SIMU_CRASH from another host must not begin a grace period.");
            _ = await service.DispatchAsync(From(crash, "127.0.0.1"), cancellationToken).ConfigureAwait(false);
            Expect(coordinator.IsGracePeriodActive(), "SM_SIMU_CRASH from this host begins a grace period.");

            XdrWriter writer = new XdrWriter();
            new mon
            {
                mon_id = new mon_id { mon_name = "x", my_id = new my_id { my_name = "y", my_prog = 1, my_vers = 1, my_proc = 1 } },
                priv = new byte[16],
            }.WriteTo(writer);
            RpcMessageEnvelope reply = await service.DispatchAsync(From(RpcMessageFactory.CreateCall(2, 100024U, 1U, 2U, procedurePayload: writer.ToArray()), "192.0.2.1"), cancellationToken).ConfigureAwait(false);
            Expect(sm_stat_res.ReadFrom(new XdrReader(reply.ProcedurePayload)).res_stat == res.STAT_FAIL, "SM_MON from another host must fail.");
        }

        private static async Task ApplicationServesNsmOverUdpAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            await store.UpsertMonitoredClientAsync(new NfsStateMonitoredClient("node-1", "host-a", "127.0.0.1", null, 1, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
            ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            await using OpenNfsServerApplication application = new OpenNfsServerApplication(node.Server, new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "127.0.0.1",
                MountPort = 0,
                NfsPort = 0,
                EnableNfs40 = false,
                EnableNsmUdp = true,
                EnableRpcBind = true,
                RpcBindPort = 0,
            });
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            NsmNotifyClient client = new NsmNotifyClient(new NfsStatusNotifierSettings { RpcBindPort = application.RpcBindPort });
            await client.NotifyAsync(IPAddress.Loopback, "host-a", 3, cancellationToken).ConfigureAwait(false);
            Expect((await store.GetMonitoredClientsAsync(null, cancellationToken).ConfigureAwait(false)).Count == 0, "The notification over UDP must reach the lock manager.");
        }

        private static async Task HostFailuresGetNlmStatusAsync(CancellationToken cancellationToken)
        {
            ThrowingNfsLocking locking = new ThrowingNfsLocking();
            ClusterStateNode node = await CreateNodeAsync(new InMemoryNfsStateStore(), "node-1", cancellationToken, wrapLocking: inner => locking).ConfigureAwait(false);
            (Exception Failure, OpenNfsNlmV4Status Lock, OpenNfsNlmV4Status Unlock)[] expectations =
            {
                (new NfsTryAgainLaterException(), OpenNfsNlmV4Status.DeniedGracePeriod, OpenNfsNlmV4Status.DeniedGracePeriod),
                (new NfsNotPermittedException(), OpenNfsNlmV4Status.Failed, OpenNfsNlmV4Status.Failed),
                (new UnauthorizedAccessException(), OpenNfsNlmV4Status.Failed, OpenNfsNlmV4Status.Failed),
                (new FileNotFoundException(), OpenNfsNlmV4Status.StaleFileHandle, OpenNfsNlmV4Status.StaleFileHandle),
                (new IOException(), OpenNfsNlmV4Status.Failed, OpenNfsNlmV4Status.DeniedGracePeriod),
                (new InvalidOperationException(), OpenNfsNlmV4Status.Failed, OpenNfsNlmV4Status.DeniedGracePeriod),
            };
            foreach ((Exception failure, OpenNfsNlmV4Status lockStatus, OpenNfsNlmV4Status unlockStatus) in expectations)
            {
                locking.Failure = failure;
                OpenNfsNlmV4Status locked = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
                OpenNfsNlmV4Status tested = await NlmTestAsync(node, 2, "host-a", 7, 0UL, 1UL, exclusive: true, cancellationToken).ConfigureAwait(false);
                OpenNfsNlmV4Status unlocked = await NlmUnlockAsync(node, 3, "host-a", 7, 0UL, 1UL, cancellationToken).ConfigureAwait(false);
                Expect(
                    locked == lockStatus && tested == lockStatus && unlocked == unlockStatus,
                    failure.GetType().Name + " gave LOCK " + locked + ", TEST " + tested + ", UNLOCK " + unlocked + ".");
            }
        }

        private static async Task FreeAllFromElsewhereAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            string? seen = null;
            ClusterStateNode node = await CreateNodeAsync(
                store,
                "node-1",
                cancellationToken,
                wrapLocking: inner =>
                {
                    seen = null;
                    return new ObservingNfsLocking(inner, () => seen = NfsCallerContext.Current?.RemoteEndPoint?.Address.ToString());
                }).ConfigureAwait(false);
            _ = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
            Expect(seen == "192.0.2.1", "NfsCallerContext.Current must name the caller, got " + seen + ".");
            XdrWriter writer = new XdrWriter();
            new nlm4_notify { name = "host-a", state = new int32 { Value = 3 } }.WriteTo(writer);
            foreach ((string address, int left) in new[] { ("192.0.2.9", 1), ("192.0.2.1", 0) })
            {
                RpcMessageEnvelope reply = await node.NlmService.DispatchAsync(From(RpcMessageFactory.CreateCall(9, 100021U, 4U, 23U, procedurePayload: writer.ToArray()), address), cancellationToken).ConfigureAwait(false);
                Expect(reply.ProcedurePayload.Length == 0 && store.LockCount == left, "FREE_ALL from " + address + " must leave " + left + " locks, left " + store.LockCount + ".");
            }
        }

        private static async Task StateStoreLockingAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node1 = await CreateNodeAsync(store, "node-1", cancellationToken, stateStoreLocking: true).ConfigureAwait(false);
            ClusterStateNode node2 = await CreateNodeAsync(store, "node-2", cancellationToken, stateStoreLocking: true).ConfigureAwait(false);
            Expect(await LockAsync(node1, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The first lock must be granted.");
            Expect(await LockAsync(node1, "host-b", "192.0.2.2", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Denied, "A conflict on one instance must be denied.");
            Expect(await LockAsync(node2, "host-b", "192.0.2.2", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Denied, "A conflict on another instance must be denied.");
            Expect(await LockAsync(node1, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "The holder may lock again.");

            ClusterStateV40Client client = new ClusterStateV40Client(node2, "v40-client", new byte[8]);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await client.OpenAsync("owner", 3U, 0U, cancellationToken).ConfigureAwait(false);
            ClusterStateLockOutcome denied = await client.LockAsync("owner", open.StateId!, "lock-owner", OpenNFS.Protocol.V40.Generated.nfs_lock_type4.WRITE_LT, 0UL, 5UL, cancellationToken).ConfigureAwait(false);
            Expect(denied.Status == OpenNFS.Protocol.V40.Generated.nfsstat4.NFS4ERR_DENIED, "An NFSv4.0 lock must conflict with an NLM lock, got " + denied.Status + ".");
            Expect(await NlmUnlockAsync(node1, 4, "host-a", 7, 0UL, 10UL, cancellationToken).ConfigureAwait(false) == OpenNfsNlmV4Status.Granted, "Unlock.");
            Expect(store.LockCount == 0, "Nothing may be left, found " + store.LockCount + " locks.");
        }

        private static async Task ReclaimPolicyAsync(CancellationToken cancellationToken)
        {
            foreach (NfsNlmReclaimPolicy policy in Enum.GetValues<NfsNlmReclaimPolicy>())
            {
                InMemoryNfsStateStore store = new InMemoryNfsStateStore();
                ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken, reclaimPolicy: policy, wrapLocking: inner => new GrantingNfsLocking()).ConfigureAwait(false);
                _ = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
                OpenNfsNlmV4Status outside = await LockAsync(node, "host-b", "192.0.2.2", cancellationToken, reclaim: true, offset: 50UL).ConfigureAwait(false);
                Expect(outside == (policy == NfsNlmReclaimPolicy.Accept ? OpenNfsNlmV4Status.Granted : OpenNfsNlmV4Status.DeniedGracePeriod), policy + " outside grace gave " + outside + ".");

                _ = await new NfsClusterGraceCoordinator(store).ReportInstanceRestartedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
                OpenNfsNlmV4Status stolen = await LockAsync(node, "host-b", "192.0.2.2", cancellationToken, reclaim: true).ConfigureAwait(false);
                Expect(stolen == (policy == NfsNlmReclaimPolicy.RequireNoOtherHolder ? OpenNfsNlmV4Status.DeniedGracePeriod : OpenNfsNlmV4Status.Granted), policy + " for another client's lock gave " + stolen + ".");
                if (policy == NfsNlmReclaimPolicy.RequireNoOtherHolder)
                {
                    OpenNfsNlmV4Status own = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken, reclaim: true).ConfigureAwait(false);
                    Expect(own == OpenNfsNlmV4Status.Granted, "The holder's own reclaim must be granted, got " + own + ".");
                }
            }
        }

        private static async Task ReclaimCompleteWaitsForNlmClientsAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            ClusterStateNode node = await CreateNodeAsync(store, "node-1", cancellationToken).ConfigureAwait(false);
            _ = await LockAsync(node, "host-a", "192.0.2.1", cancellationToken).ConfigureAwait(false);
            _ = await new NfsClusterGraceCoordinator(store).ReportInstanceRestartedAsync("node-1", cancellationToken: cancellationToken).ConfigureAwait(false);
            Expect(await store.CompleteReclaimAsync("nfs4.1:other", cancellationToken).ConfigureAwait(false) == 1, "The NLM client still has records to reclaim.");
            Expect(await store.CompleteReclaimAsync(NfsStateClientIdentities.CreateNlm("host-a"), cancellationToken).ConfigureAwait(false) == 0, "No client is left.");
        }
    }
}
