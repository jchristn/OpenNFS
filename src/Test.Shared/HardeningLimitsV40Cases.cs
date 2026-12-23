namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV40SuitePayloadSupport;
    using static Test.Shared.NfsV40SuiteRequestSupport;
    using static Test.Shared.NfsV40SuiteSetupSupport;

    /// <summary>
    /// NFSv4.0 state bounds (NfsStateLimits): each case drives the server past one bound, checks the RFC 7530 error, and
    /// checks that other clients are still served. Also lease-expiry reclamation of every kind of state.
    /// </summary>
    internal static class HardeningLimitsV40Cases
    {
        private const string SuiteId = "HardeningLimitSuites";
        private static readonly TimeSpan _LeaseWindow = TimeSpan.FromMinutes(5);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Case("V40ClientLimitRefusesWithResource", "NFSv4.0 SETCLIENTID past MaximumClients with every record confirmed gets NFS4ERR_RESOURCE (RFC 7530 16.33) and confirmed clients keep renewing", ClientLimitAsync),
                Case("V40ClientLimitEvictsOldestUnconfirmed", "NFSv4.0 SETCLIENTID at MaximumClients replaces the oldest unconfirmed record, whose SETCLIENTID_CONFIRM then gets NFS4ERR_STALE_CLIENTID", UnconfirmedEvictionAsync),
                Case("V40OpenLimitRefusesWithResource", "NFSv4.0 OPEN past MaximumOpensPerClient gets NFS4ERR_RESOURCE without advancing the open-owner seqid (RFC 7530 9.1.7) and another client can still open", OpenLimitAsync),
                Case("V40OpenOwnerLimitRefusesWithResource", "NFSv4.0 OPEN naming a new open-owner past MaximumOpenOwnersPerClient gets NFS4ERR_RESOURCE while an existing owner can still open", OpenOwnerLimitAsync),
                Case("V40LockOwnerLimitRefusesWithResource", "NFSv4.0 LOCK naming a new lock-owner past MaximumLockOwnersPerClient gets NFS4ERR_RESOURCE (RFC 7530 16.10) before the host lock is taken", LockOwnerLimitAsync),
                Case("V40LockRangeLimitRefusesWithResource", "NFSv4.0 LOCK leaving a lock-owner more than MaximumLockRangesPerOwner ranges on a file gets NFS4ERR_RESOURCE and is not held", LockRangeLimitAsync),
                Case("V40PartialUnlockKeepsRestHeld", "After a partial NFSv4.0 LOCKU the rest of the range stays held: CLOSE gets NFS4ERR_LOCKS_HELD (RFC 7530 16.2.4) and another client is still denied", PartialUnlockAsync),
                Case("V40LeaseExpiryReapsAllState", "Expired NFSv4.0 clients lose every client, owner, open, and lock record, their host and store locks, and the client record is collectable", LeaseExpiryReapsAsync),
                Case("V40IdleServerReapsWithoutRequests", "An NFSv4.0 client that stops sending requests is reaped by the periodic lease sweep even when no other request arrives", IdleSweepAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: execute);
        }

        private static async Task<LockingServiceContext> CreateAsync(
            NfsStateLimits limits,
            MutableClock clock,
            CancellationToken cancellationToken,
            InMemoryNfsStateStore? store = null,
            TimeSpan? leaseWindow = null,
            bool realClock = false)
        {
            CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\exports"] = NfsPathKind.Directory,
                    [@"C:\exports\docs"] = NfsPathKind.Directory,
                    [@"C:\exports\docs\notes.txt"] = NfsPathKind.File,
                });
            await fileSystem.WriteFileAsync(
                new NfsWriteFileRequest(@"C:\exports\docs\notes.txt", 0UL, Encoding.UTF8.GetBytes("hello-v4"), NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);

            NfsStateSettings settings = store is null
                ? new NfsStateSettings { Limits = limits }
                : new NfsStateSettings { Limits = limits, Store = store };
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", @"C:\exports")
                .UseStateSettings(settings)
                .Build();
            Nfs40CompoundService service = new Nfs40CompoundService(
                server,
                leaseWindow ?? _LeaseWindow,
                TimeSpan.FromSeconds(1),
                realClock ? null : clock.UtcNow);
            NfsFileHandle docs = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\docs"), cancellationToken).ConfigureAwait(false);
            NfsFileHandle notes = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\docs\notes.txt"), cancellationToken).ConfigureAwait(false);

            // The grace period of a fresh server ends before the cases start.
            clock.Advance(TimeSpan.FromSeconds(2));
            return new LockingServiceContext(server, service, docs, notes);
        }

        private static MutableClock NewClock()
        {
            return new MutableClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        }

        private static byte[] Verifier(int seed)
        {
            byte[] value = new byte[8];
            value[0] = (byte)seed;
            value[7] = 0x5A;
            return value;
        }

        private static async Task<COMPOUND4res> SendAsync(Nfs40CompoundService service, uint xid, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return ReadCompoundReply(await service.DispatchAsync(CreateCompoundCall(xid, "hardening", 0U, operations), cancellationToken).ConfigureAwait(false));
        }

        private static async Task<COMPOUND4res> SetClientIdAsync(Nfs40CompoundService service, string name, int seed, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(service, xid, cancellationToken, new nfs_argop4
            {
                argop = nfs_opnum4.OP_SETCLIENTID,
                opsetclientid = CreateSetClientIdArguments(name, Verifier(seed)),
            }).ConfigureAwait(false);
        }

        private static async Task<COMPOUND4res> RenewAsync(Nfs40CompoundService service, ulong clientId, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(service, xid, cancellationToken, new nfs_argop4
            {
                argop = nfs_opnum4.OP_RENEW,
                oprenew = new RENEW4args { clientid = new clientid4 { Value = clientId } },
            }).ConfigureAwait(false);
        }

        private static async Task<COMPOUND4res> OpenAsync(LockingServiceContext context, ulong clientId, string owner, uint seqid, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(context.Service, xid, cancellationToken, CreatePutFileHandleArgop(context.DocsHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN,
                opopen = CreateOpenExistingArguments(clientId, owner, seqid, (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_BOTH, (uint)Nfs40Constants.OPEN4_SHARE_DENY_NONE, "notes.txt"),
            }).ConfigureAwait(false);
        }

        private static async Task<COMPOUND4res> LockNewOwnerAsync(LockingServiceContext context, stateid4 openStateId, uint openSeqid, ulong clientId, string lockOwner, ulong offset, ulong length, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(context.Service, xid, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCK,
                oplock = CreateLockFromOpenArguments(openStateId, openSeqid, clientId, lockOwner, 1U, nfs_lock_type4.WRITE_LT, offset, length),
            }).ConfigureAwait(false);
        }

        private static async Task<COMPOUND4res> LockExistingAsync(LockingServiceContext context, stateid4 lockStateId, uint lockSeqid, ulong offset, ulong length, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(context.Service, xid, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCK,
                oplock = CreateLockExistingArguments(lockStateId, lockSeqid, nfs_lock_type4.WRITE_LT, offset, length),
            }).ConfigureAwait(false);
        }

        private static async Task<COMPOUND4res> LockTestAsync(LockingServiceContext context, ulong clientId, string lockOwner, ulong offset, ulong length, uint xid, CancellationToken cancellationToken)
        {
            return await SendAsync(context.Service, xid, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKT,
                oplockt = CreateLockTestArguments(clientId, lockOwner, nfs_lock_type4.WRITE_LT, offset, length),
            }).ConfigureAwait(false);
        }

        private static void Expect(COMPOUND4res result, nfsstat4 expected, string label)
        {
            if (result.status != expected)
            {
                throw new InvalidOperationException(label + ": expected " + expected + " but the COMPOUND returned " + result.status + ".");
            }
        }

        private static stateid4 LockStateId(COMPOUND4res result, string label)
        {
            return result.resarray?[1].oplock?.resok4?.lock_stateid
                ?? throw new InvalidOperationException(label + ": expected a lock stateid.");
        }

        private static async Task ClientLimitAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumClients = 2 }, clock, cancellationToken).ConfigureAwait(false);
            ClientSessionContext first = await CreateClientSessionAsync(context.Service, "limit-client-1", Verifier(1), 0x71000000, cancellationToken).ConfigureAwait(false);
            ClientSessionContext second = await CreateClientSessionAsync(context.Service, "limit-client-2", Verifier(2), 0x71000010, cancellationToken).ConfigureAwait(false);

            Expect(await SetClientIdAsync(context.Service, "limit-client-3", 3, 0x71000020, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "SETCLIENTID past MaximumClients");
            Expect(await SetClientIdAsync(context.Service, "limit-client-4", 4, 0x71000021, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "second SETCLIENTID past MaximumClients");
            Expect(await RenewAsync(context.Service, first.ClientId, 0x71000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "RENEW of a confirmed client at the bound");
            Expect(await RenewAsync(context.Service, second.ClientId, 0x71000031, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "RENEW of the second confirmed client");

            // A confirmed client re-registering reuses its record, so the bound does not lock it out.
            Expect(await SetClientIdAsync(context.Service, "limit-client-1", 1, 0x71000040, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "SETCLIENTID of a known client at the bound");
        }

        private static async Task UnconfirmedEvictionAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumClients = 2 }, clock, cancellationToken).ConfigureAwait(false);
            ClientSessionContext confirmed = await CreateClientSessionAsync(context.Service, "evict-confirmed", Verifier(1), 0x72000000, cancellationToken).ConfigureAwait(false);
            COMPOUND4res pending = await SetClientIdAsync(context.Service, "evict-unconfirmed", 2, 0x72000010, cancellationToken).ConfigureAwait(false);
            Expect(pending, nfsstat4.NFS4_OK, "SETCLIENTID of the unconfirmed client");
            SETCLIENTID4resok pendingResok = pending.resarray![0].opsetclientid!.resok4!;

            clock.Advance(TimeSpan.FromSeconds(1));
            Expect(await SetClientIdAsync(context.Service, "evict-newcomer", 3, 0x72000020, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "SETCLIENTID at the bound with an unconfirmed record to replace");

            COMPOUND4res staleConfirm = await SendAsync(context.Service, 0x72000030, cancellationToken, new nfs_argop4
            {
                argop = nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                opsetclientid_confirm = CreateSetClientIdConfirmArguments(pendingResok.clientid!.Value, pendingResok.setclientid_confirm!.Value!),
            }).ConfigureAwait(false);
            Expect(staleConfirm, nfsstat4.NFS4ERR_STALE_CLIENTID, "SETCLIENTID_CONFIRM of the replaced unconfirmed record");
            Expect(await RenewAsync(context.Service, confirmed.ClientId, 0x72000040, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "RENEW of the confirmed client");
        }

        private static async Task OpenLimitAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumOpensPerClient = 2 }, clock, cancellationToken).ConfigureAwait(false);
            ClientSessionContext client = await CreateClientSessionAsync(context.Service, "open-limit", Verifier(1), 0x73000000, cancellationToken).ConfigureAwait(false);
            Expect(await OpenAsync(context, client.ClientId, "owner-a", 1U, 0x73000010, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "first OPEN");
            Expect(await OpenAsync(context, client.ClientId, "owner-b", 1U, 0x73000011, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "second OPEN");
            Expect(await OpenAsync(context, client.ClientId, "owner-c", 1U, 0x73000012, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "OPEN past MaximumOpensPerClient");

            // RFC 7530 9.1.7: NFS4ERR_RESOURCE leaves no owner behind and no seqid advanced, so the retry is refused the same way.
            Expect(await OpenAsync(context, client.ClientId, "owner-c", 1U, 0x73000013, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "retried OPEN past MaximumOpensPerClient");

            ClientSessionContext other = await CreateClientSessionAsync(context.Service, "open-limit-other", Verifier(2), 0x73000020, cancellationToken).ConfigureAwait(false);
            Expect(await OpenAsync(context, other.ClientId, "owner-a", 1U, 0x73000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN by another client");
        }

        private static async Task OpenOwnerLimitAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumOpenOwnersPerClient = 1 }, clock, cancellationToken).ConfigureAwait(false);
            ConfirmedOpenStateContext opened = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "owner-limit", Verifier(1), "owner-one", 0x74000000, cancellationToken).ConfigureAwait(false);
            Expect(await OpenAsync(context, opened.ClientId, "owner-two", 1U, 0x74000010, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "OPEN by a new open-owner past MaximumOpenOwnersPerClient");
            Expect(await OpenAsync(context, opened.ClientId, "owner-one", 3U, 0x74000011, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN by the existing open-owner");

            ClientSessionContext other = await CreateClientSessionAsync(context.Service, "owner-limit-other", Verifier(2), 0x74000020, cancellationToken).ConfigureAwait(false);
            Expect(await OpenAsync(context, other.ClientId, "owner-two", 1U, 0x74000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "OPEN by another client");
        }

        private static async Task LockOwnerLimitAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumLockOwnersPerClient = 1 }, clock, cancellationToken).ConfigureAwait(false);
            ConfirmedOpenStateContext opened = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "lock-owner-limit", Verifier(1), "open-owner", 0x75000000, cancellationToken).ConfigureAwait(false);
            Expect(await LockNewOwnerAsync(context, opened.ConfirmedOpenStateId, 3U, opened.ClientId, "lock-one", 0UL, 10UL, 0x75000010, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK by the first lock-owner");
            Expect(await LockNewOwnerAsync(context, opened.ConfirmedOpenStateId, 4U, opened.ClientId, "lock-two", 100UL, 10UL, 0x75000011, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_RESOURCE, "LOCK by a new lock-owner past MaximumLockOwnersPerClient");

            // The refused owner took no host lock: a LOCKT by another client over its range is granted.
            ConfirmedOpenStateContext other = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "lock-owner-other", Verifier(2), "open-owner", 0x75000020, cancellationToken).ConfigureAwait(false);
            Expect(await LockTestAsync(context, other.ClientId, "probe", 100UL, 10UL, 0x75000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCKT over the refused range");
            Expect(await LockNewOwnerAsync(context, other.ConfirmedOpenStateId, 3U, other.ClientId, "lock-one", 200UL, 10UL, 0x75000031, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK by another client");
        }

        private static async Task LockRangeLimitAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits { MaximumLockRangesPerOwner = 2 }, clock, cancellationToken).ConfigureAwait(false);
            ConfirmedOpenStateContext opened = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "range-limit", Verifier(1), "open-owner", 0x76000000, cancellationToken).ConfigureAwait(false);
            COMPOUND4res first = await LockNewOwnerAsync(context, opened.ConfirmedOpenStateId, 3U, opened.ClientId, "ranges", 0UL, 1UL, 0x76000010, cancellationToken).ConfigureAwait(false);
            Expect(first, nfsstat4.NFS4_OK, "LOCK of the first range");
            stateid4 lockStateId = LockStateId(first, "first range");
            COMPOUND4res second = await LockExistingAsync(context, lockStateId, 2U, 10UL, 1UL, 0x76000011, cancellationToken).ConfigureAwait(false);
            Expect(second, nfsstat4.NFS4_OK, "LOCK of the second range");
            COMPOUND4res third = await LockExistingAsync(context, LockStateId(second, "second range"), 3U, 20UL, 1UL, 0x76000012, cancellationToken).ConfigureAwait(false);
            Expect(third, nfsstat4.NFS4ERR_RESOURCE, "LOCK of a third range past MaximumLockRangesPerOwner");

            ConfirmedOpenStateContext other = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "range-limit-other", Verifier(2), "open-owner", 0x76000020, cancellationToken).ConfigureAwait(false);
            Expect(await LockTestAsync(context, other.ClientId, "probe", 20UL, 1UL, 0x76000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCKT over the refused range (it is not held)");
            Expect(await LockTestAsync(context, other.ClientId, "probe", 10UL, 1UL, 0x76000031, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_DENIED, "LOCKT over a held range");
            Expect(await LockNewOwnerAsync(context, other.ConfirmedOpenStateId, 3U, other.ClientId, "ranges", 300UL, 1UL, 0x76000032, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK by another client");
        }

        private static async Task PartialUnlockAsync(CancellationToken cancellationToken)
        {
            MutableClock clock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits(), clock, cancellationToken).ConfigureAwait(false);
            ConfirmedOpenStateContext opened = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "partial-unlock", Verifier(1), "open-owner", 0x77000000, cancellationToken).ConfigureAwait(false);
            COMPOUND4res first = await LockNewOwnerAsync(context, opened.ConfirmedOpenStateId, 3U, opened.ClientId, "partial", 0UL, 10UL, 0x77000010, cancellationToken).ConfigureAwait(false);
            Expect(first, nfsstat4.NFS4_OK, "LOCK 0-9");
            COMPOUND4res second = await LockExistingAsync(context, LockStateId(first, "LOCK 0-9"), 2U, 20UL, 10UL, 0x77000011, cancellationToken).ConfigureAwait(false);
            Expect(second, nfsstat4.NFS4_OK, "LOCK 20-29");
            COMPOUND4res unlocked = await SendAsync(context.Service, 0x77000012, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_LOCKU,
                oplocku = CreateUnlockArguments(LockStateId(second, "LOCK 20-29"), 3U, nfs_lock_type4.WRITE_LT, 0UL, 10UL),
            }).ConfigureAwait(false);
            Expect(unlocked, nfsstat4.NFS4_OK, "LOCKU 0-9");

            COMPOUND4res close = await SendAsync(context.Service, 0x77000013, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
            {
                argop = nfs_opnum4.OP_CLOSE,
                opclose = new CLOSE4args { seqid = CreateSequenceId(4U), open_stateid = opened.ConfirmedOpenStateId },
            }).ConfigureAwait(false);
            Expect(close, nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE while 20-29 is still locked");

            ConfirmedOpenStateContext other = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "partial-unlock-other", Verifier(2), "open-owner", 0x77000020, cancellationToken).ConfigureAwait(false);
            Expect(await LockTestAsync(context, other.ClientId, "probe", 20UL, 10UL, 0x77000030, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_DENIED, "LOCKT over the range still held");
            Expect(await LockTestAsync(context, other.ClientId, "probe", 0UL, 10UL, 0x77000031, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCKT over the unlocked range");
        }

        private static async Task LeaseExpiryReapsAsync(CancellationToken cancellationToken)
        {
            const int ClientCount = 24;
            MutableClock clock = NewClock();
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits(), clock, cancellationToken, store).ConfigureAwait(false);
            ulong firstClientId = 0UL;
            for (int index = 0; index < ClientCount; index++)
            {
                uint xid = 0x78000000U + ((uint)index * 0x10U);
                ConfirmedOpenStateContext opened = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "reap-" + index, Verifier(index), "open-owner", xid, cancellationToken).ConfigureAwait(false);
                ulong offset = (ulong)index * 100UL;
                COMPOUND4res locked = await LockNewOwnerAsync(context, opened.ConfirmedOpenStateId, 3U, opened.ClientId, "lock-owner", offset, 10UL, xid + 4U, cancellationToken).ConfigureAwait(false);
                Expect(locked, nfsstat4.NFS4_OK, "LOCK of client " + index);
                COMPOUND4res more = await LockExistingAsync(context, LockStateId(locked, "client " + index), 2U, offset + 50UL, 10UL, xid + 5U, cancellationToken).ConfigureAwait(false);
                Expect(more, nfsstat4.NFS4_OK, "second LOCK of client " + index);

                // A partial unlock leaves one range held; expiry must still release it.
                COMPOUND4res unlocked = await SendAsync(context.Service, xid + 6U, cancellationToken, CreatePutFileHandleArgop(context.NotesHandle), new nfs_argop4
                {
                    argop = nfs_opnum4.OP_LOCKU,
                    oplocku = CreateUnlockArguments(LockStateId(more, "client " + index), 3U, nfs_lock_type4.WRITE_LT, offset, 10UL),
                }).ConfigureAwait(false);
                Expect(unlocked, nfsstat4.NFS4_OK, "LOCKU of client " + index);
                if (index == 0)
                {
                    firstClientId = opened.ClientId;
                }
            }

            Nfs40CompoundExecutor executor = context.Service.Executor;
            if (executor.StateManager.TotalRecordCount == 0 || store.LockCount == 0)
            {
                throw new InvalidOperationException("Expected the clients to hold state before their leases ran out.");
            }

            WeakReference reference = CaptureClientRecord(executor, firstClientId);
            clock.Advance(_LeaseWindow + TimeSpan.FromMinutes(1));
            await executor.SweepExpiredStateAsync(cancellationToken).ConfigureAwait(false);

            int remaining = executor.StateManager.TotalRecordCount;
            if (remaining != 0)
            {
                throw new InvalidOperationException("Expected every NFSv4.0 record to be reaped after lease expiry, but " + remaining + " remain.");
            }

            if (store.ClientCount != 0 || store.OpenCount != 0 || store.LockCount != 0)
            {
                throw new InvalidOperationException(
                    "Expected the state store to be empty after lease expiry (clients " + store.ClientCount + ", opens " + store.OpenCount + ", locks " + store.LockCount + ").");
            }

            for (int attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            if (reference.IsAlive)
            {
                throw new InvalidOperationException("Expected the reaped NFSv4.0 client record to be collectable.");
            }

            // The host locks went with the leases: a new client can lock every range the expired clients held.
            ConfirmedOpenStateContext probe = await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "reap-probe", Verifier(200), "open-owner", 0x79000000, cancellationToken).ConfigureAwait(false);
            Expect(await LockNewOwnerAsync(context, probe.ConfirmedOpenStateId, 3U, probe.ClientId, "probe", 0UL, ulong.MaxValue, 0x79000010, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "LOCK of the whole file after expiry");
        }

        private static async Task IdleSweepAsync(CancellationToken cancellationToken)
        {
            MutableClock unusedClock = NewClock();
            LockingServiceContext context = await CreateAsync(new NfsStateLimits(), unusedClock, cancellationToken, leaseWindow: TimeSpan.FromSeconds(2), realClock: true).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromSeconds(1.2), cancellationToken).ConfigureAwait(false);
            await CreateConfirmedOpenStateForClientAsync(context.Service, context.DocsHandle, "idle-sweep", Verifier(1), "open-owner", 0x7A000000, cancellationToken).ConfigureAwait(false);
            Nfs40CompoundExecutor executor = context.Service.Executor;
            if (executor.StateManager.TotalRecordCount == 0)
            {
                throw new InvalidOperationException("Expected the client to hold state before it went idle.");
            }

            DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(15);
            while (executor.StateManager.TotalRecordCount != 0)
            {
                if (DateTimeOffset.UtcNow > deadline)
                {
                    throw new InvalidOperationException("Expected the periodic lease sweep to reap the idle client within 15 seconds; " + executor.StateManager.TotalRecordCount + " records remain.");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
            }

            GC.KeepAlive(context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CaptureClientRecord(Nfs40CompoundExecutor executor, ulong clientId)
        {
            object record = executor.StateManager.FindClientRecord(clientId)
                ?? throw new InvalidOperationException("Expected the client record to exist before expiry.");
            return new WeakReference(record);
        }
    }
}
