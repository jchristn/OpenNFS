namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Touchstone.Core;

    /// <summary>
    /// NLM v4 server compliance cases (RFC 1813 6.1 and 6.2; X/Open XNFS Chapter 10) over TCP against an in-process
    /// server with byte-range locking.
    /// </summary>
    internal static class NlmV4ServerCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NlmV4;

        private const uint Lock = (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK;

        private const uint NmLock = (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_NM_LOCK;

        private const uint Share = (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_SHARE;

        private const uint Unshare = (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNSHARE;

        private const string CallbackSkip = "Known violation: OpenNfsServerApplication wires the no-op NLM callback dispatcher and the server keeps no RPC client to the caller's lock manager, so this server-to-client procedure is never sent; implementing it needs an outbound NLM client (portmapper lookup of the caller, then the call).";

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "NullReturnsEmptySuccess", "RFC 1813 6.2: NLM NULL returns void, procedure 16 is PROC_UNAVAIL and NLM version 3 is PROG_MISMATCH naming version 4", new[] { "NULL" }, NullAsync),
                ComplianceCases.Server(Protocol, "TestReportsGrantedAndConflictingHolder", "RFC 1813 6.2: TEST of a free range is NLM4_GRANTED; of a range another owner holds is NLM4_DENIED with that holder's svid, oh, offset, length and mode; the cookie is echoed", new[] { "TEST" }, TestAsync, new[] { "TEST:NLM4_DENIED" }),
                ComplianceCases.Server(Protocol, "LockGrantsDeniesAndBlocks", "RFC 1813 6.2: LOCK of a free range is NLM4_GRANTED; a conflicting non-blocking LOCK is NLM4_DENIED and a blocking one NLM4_BLOCKED; shared locks coexist", new[] { "LOCK" }, LockAsync, new[] { "LOCK:NLM4_DENIED", "LOCK:NLM4_BLOCKED" }),
                ComplianceCases.Server(Protocol, "CancelWithdrawsBlockedLock", "RFC 1813 6.2: CANCEL of a blocked LOCK is NLM4_GRANTED and the waiter does not get the lock later", new[] { "CANCEL" }, CancelAsync),
                ComplianceCases.Server(Protocol, "UnlockReleasesRange", "RFC 1813 6.2: UNLOCK is NLM4_GRANTED, frees the range for other owners, and unlocking a range not held also succeeds", new[] { "UNLOCK" }, UnlockAsync),
                ComplianceCases.Server(Protocol, "StaleHandleIsStaleFh", "RFC 1813 6.1 (nlm4_stats): TEST, LOCK and UNLOCK of a handle whose file was removed are NLM4_STALE_FH", new[] { "TEST", "LOCK", "UNLOCK" }, StaleAsync, new[] { "TEST:NLM4_STALE_FH", "LOCK:NLM4_STALE_FH", "UNLOCK:NLM4_STALE_FH" }),
                ComplianceCases.Server(Protocol, "GracePeriodDeniesNewLocks", "RFC 1813 6.1 (nlm4_stats) and X/Open XNFS 10: after a restart, LOCK without reclaim is NLM4_DENIED_GRACE_PERIOD while a reclaim is granted", new[] { "LOCK", "TEST" }, GraceAsync, new[] { "LOCK:NLM4_DENIED_GRACE_PERIOD", "TEST:NLM4_DENIED_GRACE_PERIOD" }),
                ComplianceCases.Server(Protocol, "GarbageArgumentsAreRejected", "RFC 5531 Section 9: truncated arguments to TEST, LOCK, CANCEL, UNLOCK, the _MSG procedures, GRANTED_RES, SHARE, UNSHARE, NM_LOCK and FREE_ALL are GARBAGE_ARGS", new[] { "TEST", "LOCK", "CANCEL", "UNLOCK", "TEST_MSG", "LOCK_MSG", "CANCEL_MSG", "UNLOCK_MSG", "GRANTED_RES", "SHARE", "UNSHARE", "NM_LOCK", "FREE_ALL" }, GarbageAsync, new[] { "TEST:GARBAGE_ARGS", "LOCK:GARBAGE_ARGS", "CANCEL:GARBAGE_ARGS", "UNLOCK:GARBAGE_ARGS", "TEST_MSG:GARBAGE_ARGS", "LOCK_MSG:GARBAGE_ARGS", "CANCEL_MSG:GARBAGE_ARGS", "UNLOCK_MSG:GARBAGE_ARGS", "GRANTED_RES:GARBAGE_ARGS", "SHARE:GARBAGE_ARGS", "UNSHARE:GARBAGE_ARGS", "NM_LOCK:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "MessageProceduresReturnVoidAndAct", "RFC 1813 6.2: TEST_MSG, LOCK_MSG, CANCEL_MSG and UNLOCK_MSG return void at once and perform the request (LOCK_MSG takes the lock, UNLOCK_MSG frees it)", new[] { "TEST_MSG", "LOCK_MSG", "CANCEL_MSG", "UNLOCK_MSG" }, MessageAsync),
                ComplianceCases.Server(Protocol, "GrantedResIsAcknowledged", "RFC 1813 6.2: GRANTED_RES carrying an nlm4_res is accepted with a void reply", new[] { "GRANTED_RES" }, GrantedResAsync),
                ComplianceCases.Server(Protocol, "NmLockBehavesLikeLock", "RFC 1813 6.2: NM_LOCK is LOCK without status monitoring: it grants a free range, echoes the cookie and answers a non-blocking conflict with NLM4_DENIED", new[] { "NM_LOCK" }, NmLockAsync, new[] { "NM_LOCK:NLM4_DENIED" }),
                ComplianceCases.Server(Protocol, "ShareReservationsConflictByModeAndAccess", "RFC 1813 6.2 and X/Open XNFS 10: SHARE grants compatible reservations, denies one whose access meets another owner's deny mode, UNSHARE releases it, and a stale handle is NLM4_STALE_FH", new[] { "SHARE", "UNSHARE" }, ShareAsync, new[] { "SHARE:NLM4_DENIED", "SHARE:NLM4_STALE_FH" }),
                ComplianceCases.Server(Protocol, "ShareForWriteOnReadOnlyExportIsRofs", "RFC 1813 6.1 (nlm4_stats): a SHARE asking for write access on a read-only export is NLM4_ROFS", new[] { "SHARE" }, ShareReadOnlyAsync, new[] { "SHARE:NLM4_ROFS" }),
                ComplianceCases.Server(Protocol, "FreeAllReleasesCallerLocks", "RFC 1813 6.2: FREE_ALL returns void and releases every lock and share of the named client, leaving other clients' locks; truncated arguments are GARBAGE_ARGS", new[] { "FREE_ALL" }, FreeAllAsync, new[] { "FREE_ALL:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "IncomingGrantedMatchesNoBlockedRequest", "RFC 1813 6.2: GRANTED sent to this server, which has no blocked client-side request, is NLM4_DENIED with the cookie echoed and takes no lock; GRANTED_MSG returns void", new[] { "GRANTED", "GRANTED_MSG" }, IncomingGrantedAsync, new[] { "GRANTED:NLM4_DENIED" }),
                ComplianceCases.Server(Protocol, "GrantedCallbackIsSent", "RFC 1813 6.2: when a blocked LOCK is later granted the server calls NLMPROC4_GRANTED (or GRANTED_MSG) on the client", new[] { "GRANTED", "GRANTED_MSG" }, NotRunAsync, skipReason: CallbackSkip),
                ComplianceCases.Server(Protocol, "MessageResultsAreSent", "RFC 1813 6.2: after a _MSG request the server sends the matching TEST_RES, LOCK_RES, CANCEL_RES or UNLOCK_RES to the client", new[] { "TEST_RES", "LOCK_RES", "CANCEL_RES", "UNLOCK_RES" }, NotRunAsync, skipReason: CallbackSkip),
            };
        }

        private static async Task WithNlmAsync(Func<V3ComplianceServer, V3ComplianceConnection, V3ComplianceConnection, byte[], CancellationToken, Task> body, CancellationToken cancellationToken)
        {
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: true, cancellationToken).ConfigureAwait(false);
            byte[] root = await server.MountAsync(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            await using V3ComplianceConnection nfs = await V3ComplianceConnection.ConnectNfsAsync(server, cancellationToken).ConfigureAwait(false);
            await using V3ComplianceConnection nlm = await NlmV4Wire.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            await body(server, nfs, nlm, root, cancellationToken).ConfigureAwait(false);
        }

        private static Task NotRunAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    RpcMessageEnvelope reply = await NlmV4Wire.RawAsync(nlm, 0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "NLM NULL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "NLM NULL returns void.");
                    RpcMessageEnvelope unknown = await NlmV4Wire.RawAsync(nlm, 16, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(unknown, accept_stat.PROC_UNAVAIL, "NLM procedure 16");
                    await using V3ComplianceConnection v3 = await V3ComplianceConnection.ConnectAsync(server.NlmPort, (uint)NLM_PROG_Program.Program, 3, ct).ConfigureAwait(false);
                    RpcMessageEnvelope mismatch = await v3.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(mismatch, accept_stat.PROG_MISMATCH, "NLM version 3 NULL");
                    accepted_reply_reply_data_mismatch_info? range = mismatch.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
                    V3Expect.True(range is not null && range.low <= 4 && range.high >= 4, "PROG_MISMATCH must include version 4.");
                },
                cancellationToken);
        }

        private static Task TestAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "t.bin", ct).ConfigureAwait(false);
                    nlm4_testres free = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 100), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(free.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST of a free range");
                    V3Expect.True(free.cookie?.Value?.SequenceEqual(new byte[] { 7 }) == true, "TEST must echo the cookie.");

                    nlm4_res held = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 2, 10, 20), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(held.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK 10..30 by owner 2");
                    nlm4_testres conflict = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 100), false, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(conflict.test_stat?.stat, nlm4_stats.NLM4_DENIED, "TEST over another owner's exclusive lock");
                    nlm4_holder holder = conflict.test_stat!.holder ?? throw new InvalidOperationException("TEST NLM4_DENIED must carry the holder.");
                    V3Expect.True(holder.exclusive && holder.svid?.Value == 1002 && holder.oh?.Value?.SequenceEqual(new byte[] { 2, 0x4F, 0x48 }) == true && holder.l_offset?.Value == 10 && holder.l_len?.Value == 20, "TEST holder must describe owner 2's exclusive lock at 10 for 20 bytes.");
                    nlm4_testres own = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 2, 0, 100), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(own.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST by the owner of the lock");
                },
                cancellationToken);
        }

        private static Task LockAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "l.bin", ct).ConfigureAwait(false);
                    nlm4_res first = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 50), false, true, false, new byte[] { 0xC1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(first.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK of a free range");
                    V3Expect.True(first.cookie?.Value?.SequenceEqual(new byte[] { 0xC1 }) == true, "LOCK must echo the cookie.");
                    nlm4_res denied = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 2, 25, 50), false, true, false, new byte[] { 0xC2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(denied.stat?.stat, nlm4_stats.NLM4_DENIED, "Conflicting non-blocking LOCK");
                    nlm4_res blocked = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 2, 25, 50), true, true, false, new byte[] { 0xC3 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(blocked.stat?.stat, nlm4_stats.NLM4_BLOCKED, "Conflicting blocking LOCK");
                    _ = await NlmV4Wire.CancelAsync(nlm, NlmV4Wire.Lock(file, 2, 25, 50), ct).ConfigureAwait(false);

                    nlm4_res shared1 = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 3, 100, 10), false, false, false, new byte[] { 0xC4 }, ct).ConfigureAwait(false);
                    nlm4_res shared2 = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 4, 100, 10), false, false, false, new byte[] { 0xC5 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(shared1.stat?.stat, nlm4_stats.NLM4_GRANTED, "Shared LOCK by owner 3");
                    NlmV4Wire.Expect(shared2.stat?.stat, nlm4_stats.NLM4_GRANTED, "Shared LOCK by owner 4 over owner 3's shared lock");
                    nlm4_res exclusive = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 5, 105, 1), false, true, false, new byte[] { 0xC6 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(exclusive.stat?.stat, nlm4_stats.NLM4_DENIED, "Exclusive LOCK over shared locks");
                },
                cancellationToken);
        }

        private static Task CancelAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "c.bin", ct).ConfigureAwait(false);
                    _ = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 10), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    nlm4_res blocked = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 2, 0, 10), true, true, false, new byte[] { 2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(blocked.stat?.stat, nlm4_stats.NLM4_BLOCKED, "Blocking LOCK");
                    nlm4_res cancel = await NlmV4Wire.CancelAsync(nlm, NlmV4Wire.Lock(file, 2, 0, 10), ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(cancel.stat?.stat, nlm4_stats.NLM4_GRANTED, "CANCEL of the blocked LOCK");
                    V3Expect.True(cancel.cookie?.Value?.SequenceEqual(new byte[] { 8 }) == true, "CANCEL must echo the cookie.");
                    _ = await NlmV4Wire.UnlockAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 10), ct).ConfigureAwait(false);
                    nlm4_testres after = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 3, 0, 10), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(after.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST after the holder unlocked: the cancelled waiter must not hold the range");
                },
                cancellationToken);
        }

        private static Task UnlockAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "u.bin", ct).ConfigureAwait(false);
                    _ = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 0), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    nlm4_res unlock = await NlmV4Wire.UnlockAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 0), ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(unlock.stat?.stat, nlm4_stats.NLM4_GRANTED, "UNLOCK");
                    V3Expect.True(unlock.cookie?.Value?.SequenceEqual(new byte[] { 9 }) == true, "UNLOCK must echo the cookie.");
                    nlm4_res other = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 2, 0, 0), false, true, false, new byte[] { 2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(other.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK by another owner after UNLOCK");
                    nlm4_res notHeld = await NlmV4Wire.UnlockAsync(nlm, NlmV4Wire.Lock(file, 3, 0, 0), ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(notHeld.stat?.stat, nlm4_stats.NLM4_GRANTED, "UNLOCK of a range the owner does not hold");
                },
                cancellationToken);
        }

        private static Task StaleAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "gone.bin", ct).ConfigureAwait(false);
                    File.Delete(Path.Combine(server.ExportDirectory, "gone.bin"));
                    nlm4_testres test = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 1), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(test.test_stat?.stat, nlm4_stats.NLM4_STALE_FH, "TEST of a removed file");
                    nlm4_res lockResult = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 1), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(lockResult.stat?.stat, nlm4_stats.NLM4_STALE_FH, "LOCK of a removed file");
                    nlm4_res unlock = await NlmV4Wire.UnlockAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 1), ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(unlock.stat?.stat, nlm4_stats.NLM4_STALE_FH, "UNLOCK of a removed file");
                },
                cancellationToken);
        }

        private static Task GraceAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "g.bin", ct).ConfigureAwait(false);
                    await using V3ComplianceConnection nsm = await NsmV1Wire.ConnectAsync(server, ct).ConfigureAwait(false);
                    RpcMessageEnvelope crash = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_SIMU_CRASH, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(crash, accept_stat.SUCCESS, "SM_SIMU_CRASH");
                    nlm4_res fresh = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 10), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(fresh.stat?.stat, nlm4_stats.NLM4_DENIED_GRACE_PERIOD, "LOCK without reclaim during the grace period");
                    nlm4_testres test = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 1, 0, 10), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(test.test_stat?.stat, nlm4_stats.NLM4_DENIED_GRACE_PERIOD, "TEST during the grace period");
                    nlm4_res reclaim = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 10), false, true, true, new byte[] { 2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(reclaim.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK with reclaim during the grace period");
                },
                cancellationToken);
        }

        private static Task GarbageAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    uint[] procedures = new uint[] { 1, 2, 3, 4, 6, 7, 8, 9, 15, 20, 21, 22, 23 };
                    List<string> failures = new List<string>();
                    foreach (uint procedure in procedures)
                    {
                        RpcMessageEnvelope reply = await NlmV4Wire.RawAsync(nlm, procedure, new byte[] { 0, 0, 0, 4, 1 }, ct).ConfigureAwait(false);
                        if (V3ComplianceRpc.AcceptStatus(reply) != accept_stat.GARBAGE_ARGS)
                        {
                            failures.Add(procedure + ": " + V3ComplianceRpc.DescribeReply(reply));
                        }
                    }

                    V3Expect.True(failures.Count == 0, "Truncated NLM arguments must be GARBAGE_ARGS. Violations: " + string.Join("; ", failures) + ".");
                },
                cancellationToken);
        }

        private static Task MessageAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "m.bin", ct).ConfigureAwait(false);
                    nlm4_lock owned = NlmV4Wire.Lock(file, 1, 0, 10);
                    byte[] lockMessage = V3ComplianceRpc.Encode(new nlm4_lockargs { cookie = NlmV4Wire.Net(new byte[] { 1 }), block = false, exclusive = true, alock = owned, reclaim = false, state = new int32 { Value = 1 } }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope lockReply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK_MSG, lockMessage, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(lockReply, accept_stat.SUCCESS, "LOCK_MSG");
                    V3Expect.True(lockReply.ProcedurePayload.Length == 0, "LOCK_MSG returns void.");
                    nlm4_testres heldByOne = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 2, 0, 10), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(heldByOne.test_stat?.stat, nlm4_stats.NLM4_DENIED, "TEST after LOCK_MSG: the message must have taken the lock");

                    byte[] testMessage = V3ComplianceRpc.Encode(new nlm4_testargs { cookie = NlmV4Wire.Net(new byte[] { 2 }), exclusive = true, alock = NlmV4Wire.Lock(file, 2, 0, 10) }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope testReply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST_MSG, testMessage, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(testReply, accept_stat.SUCCESS, "TEST_MSG");
                    V3Expect.True(testReply.ProcedurePayload.Length == 0, "TEST_MSG returns void.");

                    byte[] cancelMessage = V3ComplianceRpc.Encode(new nlm4_cancargs { cookie = NlmV4Wire.Net(new byte[] { 3 }), block = true, exclusive = true, alock = NlmV4Wire.Lock(file, 2, 0, 10) }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope cancelReply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_CANCEL_MSG, cancelMessage, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(cancelReply, accept_stat.SUCCESS, "CANCEL_MSG");
                    V3Expect.True(cancelReply.ProcedurePayload.Length == 0, "CANCEL_MSG returns void.");

                    byte[] unlockMessage = V3ComplianceRpc.Encode(new nlm4_unlockargs { cookie = NlmV4Wire.Net(new byte[] { 4 }), alock = owned }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope unlockReply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK_MSG, unlockMessage, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(unlockReply, accept_stat.SUCCESS, "UNLOCK_MSG");
                    V3Expect.True(unlockReply.ProcedurePayload.Length == 0, "UNLOCK_MSG returns void.");
                    nlm4_testres free = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 2, 0, 10), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(free.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST after UNLOCK_MSG: the message must have freed the lock");
                },
                cancellationToken);
        }

        private static Task GrantedResAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] payload = V3ComplianceRpc.Encode(new nlm4_res { cookie = NlmV4Wire.Net(new byte[] { 1 }), stat = new nlm4_stat { stat = nlm4_stats.NLM4_GRANTED } }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope reply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED_RES, payload, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "GRANTED_RES");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "GRANTED_RES returns void.");
                },
                cancellationToken);
        }

        private static Task NmLockAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "nm.bin", ct).ConfigureAwait(false);
                    nlm4_res first = await NlmV4Wire.LockAsync(nlm, NmLock, NlmV4Wire.Lock(file, 1, 0, 10), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(first.stat?.stat, nlm4_stats.NLM4_GRANTED, "NM_LOCK of a free range");
                    V3Expect.True(first.cookie?.Value?.SequenceEqual(new byte[] { 1 }) == true, "NM_LOCK must echo the cookie.");
                    nlm4_res conflict = await NlmV4Wire.LockAsync(nlm, NmLock, NlmV4Wire.Lock(file, 2, 0, 10), false, true, false, new byte[] { 2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(conflict.stat?.stat, nlm4_stats.NLM4_DENIED, "Conflicting non-blocking NM_LOCK");
                },
                cancellationToken);
        }

        private static Task ShareAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "s.bin", ct).ConfigureAwait(false);
                    nlm4_shareres reader = await NlmV4Wire.ShareAsync(nlm, Share, file, 1, fsh4_mode.fsm_DW, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(reader.stat, nlm4_stats.NLM4_GRANTED, "SHARE read, deny write");
                    V3Expect.True(reader.cookie?.Value?.SequenceEqual(new byte[] { 5, 1 }) == true && reader.sequence is not null, "SHARE must echo the cookie and carry sequence.");
                    nlm4_shareres otherReader = await NlmV4Wire.ShareAsync(nlm, Share, file, 2, fsh4_mode.fsm_DN, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(otherReader.stat, nlm4_stats.NLM4_GRANTED, "A second reader that denies nothing");
                    nlm4_shareres writer = await NlmV4Wire.ShareAsync(nlm, Share, file, 3, fsh4_mode.fsm_DN, fsh4_access.fsa_W, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(writer.stat, nlm4_stats.NLM4_DENIED, "A writer while owner 1 denies writes");
                    nlm4_shareres denyRead = await NlmV4Wire.ShareAsync(nlm, Share, file, 3, fsh4_mode.fsm_DR, fsh4_access.fsa_NONE, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(denyRead.stat, nlm4_stats.NLM4_DENIED, "Denying reads while others read");

                    nlm4_shareres unshare = await NlmV4Wire.ShareAsync(nlm, Unshare, file, 1, fsh4_mode.fsm_DW, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(unshare.stat, nlm4_stats.NLM4_GRANTED, "UNSHARE of owner 1");
                    nlm4_shareres writerAfter = await NlmV4Wire.ShareAsync(nlm, Share, file, 3, fsh4_mode.fsm_DN, fsh4_access.fsa_W, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(writerAfter.stat, nlm4_stats.NLM4_GRANTED, "The writer after owner 1 unshared");

                    File.Delete(Path.Combine(server.ExportDirectory, "s.bin"));
                    nlm4_shareres stale = await NlmV4Wire.ShareAsync(nlm, Share, file, 4, fsh4_mode.fsm_DN, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(stale.stat, nlm4_stats.NLM4_STALE_FH, "SHARE of a removed file");
                },
                cancellationToken);
        }

        private static Task ShareReadOnlyAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    nlm4_shareres write = await NlmV4Wire.ShareAsync(nlm, Share, file, 1, fsh4_mode.fsm_DN, fsh4_access.fsa_RW, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(write.stat, nlm4_stats.NLM4_ROFS, "SHARE for write on a read-only export");
                    nlm4_shareres read = await NlmV4Wire.ShareAsync(nlm, Share, file, 1, fsh4_mode.fsm_DN, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(read.stat, nlm4_stats.NLM4_GRANTED, "SHARE for read on a read-only export");
                },
                cancellationToken);
        }

        private static Task FreeAllAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f.bin", ct).ConfigureAwait(false);
                    nlm4_res held = await NlmV4Wire.LockAsync(nlm, Lock, NlmV4Wire.Lock(file, 1, 0, 10), false, true, false, new byte[] { 1 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(held.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK 0..10 by the rebooting client");
                    nlm4_lock otherClient = NlmV4Wire.Lock(file, 2, 100, 10);
                    otherClient.caller_name = "other-client";
                    nlm4_res other = await NlmV4Wire.LockAsync(nlm, Lock, otherClient, false, true, false, new byte[] { 2 }, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(other.stat?.stat, nlm4_stats.NLM4_GRANTED, "LOCK 100..110 by another client");
                    nlm4_shareres share = await NlmV4Wire.ShareAsync(nlm, Share, file, 1, fsh4_mode.fsm_DW, fsh4_access.fsa_R, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(share.stat, nlm4_stats.NLM4_GRANTED, "SHARE deny write by the rebooting client");

                    byte[] payload = V3ComplianceRpc.Encode(new nlm4_notify { name = NlmV4Wire.CallerName, state = new int32 { Value = 3 } }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope reply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_FREE_ALL, payload, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "FREE_ALL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "FREE_ALL returns void.");

                    nlm4_lock probe = NlmV4Wire.Lock(file, 3, 0, 10);
                    probe.caller_name = "probe-client";
                    nlm4_testres freed = await NlmV4Wire.TestAsync(nlm, probe, true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(freed.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST of the freed client's range after FREE_ALL");
                    nlm4_lock probeOther = NlmV4Wire.Lock(file, 3, 100, 10);
                    probeOther.caller_name = "probe-client";
                    nlm4_testres kept = await NlmV4Wire.TestAsync(nlm, probeOther, true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(kept.test_stat?.stat, nlm4_stats.NLM4_DENIED, "TEST of another client's range after FREE_ALL");
                    nlm4_shareres writer = await NlmV4Wire.ShareAsync(nlm, Share, file, 9, fsh4_mode.fsm_DN, fsh4_access.fsa_W, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(writer.stat, nlm4_stats.NLM4_GRANTED, "SHARE for write after FREE_ALL dropped the deny-write share");
                },
                cancellationToken);
        }

        private static Task IncomingGrantedAsync(CancellationToken cancellationToken)
        {
            return WithNlmAsync(
                async (server, nfs, nlm, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "gr.bin", ct).ConfigureAwait(false);
                    nlm4_testargs arguments = new nlm4_testargs { cookie = NlmV4Wire.Net(new byte[] { 0x6E }), exclusive = true, alock = NlmV4Wire.Lock(file, 1, 0, 10) };
                    nlm4_res granted = await nlm.CallAsync((uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED, arguments, static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom, "NLM GRANTED", ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(granted.stat?.stat, nlm4_stats.NLM4_DENIED, "GRANTED with no matching blocked request");
                    V3Expect.True(granted.cookie?.Value?.SequenceEqual(new byte[] { 0x6E }) == true, "GRANTED must echo the cookie.");
                    byte[] message = V3ComplianceRpc.Encode(arguments, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope messageReply = await NlmV4Wire.RawAsync(nlm, (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_GRANTED_MSG, message, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(messageReply, accept_stat.SUCCESS, "GRANTED_MSG");
                    V3Expect.True(messageReply.ProcedurePayload.Length == 0, "GRANTED_MSG returns void.");
                    nlm4_testres free = await NlmV4Wire.TestAsync(nlm, NlmV4Wire.Lock(file, 2, 0, 10), true, ct).ConfigureAwait(false);
                    NlmV4Wire.Expect(free.test_stat?.stat, nlm4_stats.NLM4_GRANTED, "TEST after GRANTED and GRANTED_MSG: neither may take a lock");
                },
                cancellationToken);
        }
    }
}
