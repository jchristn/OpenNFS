namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Touchstone.Core;

    /// <summary>
    /// NSM v1 server compliance cases (X/Open XNFS Chapter 11) over TCP against an in-process server.
    /// </summary>
    internal static class NsmV1ServerCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NsmV1;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "NullReturnsEmptySuccess", "X/Open XNFS 11: SM_NULL returns void, procedure 7 is PROC_UNAVAIL and version 2 is PROG_MISMATCH naming version 1", new[] { "SM_NULL" }, NullAsync),
                ComplianceCases.Server(Protocol, "StatSucceedsWithPositiveState", "X/Open XNFS 11: SM_STAT of a host name is STAT_SUCC with a positive state number; a truncated name is GARBAGE_ARGS", new[] { "SM_STAT" }, StatAsync, new[] { "SM_STAT:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "MonitorRegistersAndReturnsLocalState", "X/Open XNFS 11: SM_MON is STAT_SUCC with the local state; an empty mon_name or a priv that is not 16 bytes is GARBAGE_ARGS", new[] { "SM_MON" }, MonitorAsync, new[] { "SM_MON:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "UnmonitorReturnsLocalState", "X/Open XNFS 11: SM_UNMON returns sm_stat with the local state, also for a host never monitored; truncated arguments are GARBAGE_ARGS", new[] { "SM_UNMON" }, UnmonitorAsync, new[] { "SM_UNMON:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "UnmonitorAllReturnsLocalState", "X/Open XNFS 11: SM_UNMON_ALL returns sm_stat with the local state; truncated arguments are GARBAGE_ARGS", new[] { "SM_UNMON_ALL" }, UnmonitorAllAsync, new[] { "SM_UNMON_ALL:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "SimulatedCrashChangesState", "X/Open XNFS 11: SM_SIMU_CRASH returns void and the local state number SM_MON reports afterwards changes", new[] { "SM_SIMU_CRASH" }, CrashAsync),
                ComplianceCases.Server(Protocol, "NotifyIsAcceptedWithVoid", "X/Open XNFS 11: SM_NOTIFY returns void; truncated arguments are GARBAGE_ARGS", new[] { "SM_NOTIFY" }, NotifyAsync, new[] { "SM_NOTIFY:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "StatReportsLocalStateAfterNotify", "X/Open XNFS 11: SM_STAT returns the state of the local status monitor, not the last state a peer sent in SM_NOTIFY", new[] { "SM_STAT", "SM_NOTIFY" }, StatAfterNotifyAsync),
                ComplianceCases.Server(Protocol, "StateIsOddAfterRecovery", "X/Open XNFS 11: the state number is even while the host is down and odd once it is up, so a simulated crash and recovery advances it by two", new[] { "SM_SIMU_CRASH", "SM_STAT" }, OddStateAsync),
            };
        }

        private static my_id Me()
        {
            return new my_id { my_name = "onfs-comp-v3-client", my_prog = 100021, my_vers = 4, my_proc = 16 };
        }

        private static mon Monitor(string host, byte[] priv)
        {
            return new mon { mon_id = new mon_id { mon_name = host, my_id = Me() }, priv = priv };
        }

        private static async Task WithNsmAsync(Func<V3ComplianceServer, V3ComplianceConnection, CancellationToken, Task> body, CancellationToken cancellationToken)
        {
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: true, cancellationToken).ConfigureAwait(false);
            await using V3ComplianceConnection nsm = await NsmV1Wire.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            await body(server, nsm, cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExpectGarbageAsync(V3ComplianceConnection nsm, uint procedure, byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await nsm.CallAsync(procedure, payload, cancellationToken).ConfigureAwait(false);
            V3ComplianceRpc.ExpectAccepted(reply, accept_stat.GARBAGE_ARGS, context);
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    RpcMessageEnvelope reply = await nsm.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "SM_NULL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "SM_NULL returns void.");
                    RpcMessageEnvelope unknown = await nsm.CallAsync(7, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(unknown, accept_stat.PROC_UNAVAIL, "NSM procedure 7");
                    await using V3ComplianceConnection v2 = await V3ComplianceConnection.ConnectAsync(server.NsmPort, (uint)SM_PROG_Program.Program, 2, ct).ConfigureAwait(false);
                    RpcMessageEnvelope mismatch = await v2.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(mismatch, accept_stat.PROG_MISMATCH, "NSM version 2 NULL");
                    accepted_reply_reply_data_mismatch_info? range = mismatch.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
                    V3Expect.True(range is not null && range.low <= 1 && range.high >= 1, "PROG_MISMATCH must include version 1.");
                },
                cancellationToken);
        }

        private static Task StatAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res result = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new sm_name { mon_name = "peer.example" }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_STAT", ct).ConfigureAwait(false);
                    V3Expect.True(result.res_stat == res.STAT_SUCC && result.state > 0, "SM_STAT must be STAT_SUCC with a positive state, got " + result.res_stat + " state " + result.state + ".");
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new byte[] { 0, 0, 0, 9, 1 }, "SM_STAT truncated", ct).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static Task MonitorAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res result = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_MON", ct).ConfigureAwait(false);
                    V3Expect.True(result.res_stat == res.STAT_SUCC && result.state > 0, "SM_MON must be STAT_SUCC with the local state.");
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, V3ComplianceRpc.Encode(Monitor(string.Empty, new byte[16]), static (v, w) => v.WriteTo(w)), "SM_MON with an empty mon_name", ct).ConfigureAwait(false);
                    byte[] shortPriv = V3ComplianceRpc.Encode(Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w));
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, shortPriv.AsSpan(0, shortPriv.Length - 4).ToArray(), "SM_MON with a priv shorter than 16 bytes", ct).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static Task UnmonitorAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res registered = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_MON", ct).ConfigureAwait(false);
                    sm_stat removed = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_UNMON, new mon_id { mon_name = "peer.example", my_id = Me() }, static (v, w) => v.WriteTo(w), sm_stat.ReadFrom, "SM_UNMON", ct).ConfigureAwait(false);
                    V3Expect.True(removed.state == registered.state, "SM_UNMON must return the local state.");
                    sm_stat never = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_UNMON, new mon_id { mon_name = "never.example", my_id = Me() }, static (v, w) => v.WriteTo(w), sm_stat.ReadFrom, "SM_UNMON never monitored", ct).ConfigureAwait(false);
                    V3Expect.True(never.state == registered.state, "SM_UNMON of a host never monitored must still return the local state.");
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_UNMON, new byte[] { 0, 0, 0, 9, 1 }, "SM_UNMON truncated", ct).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static Task UnmonitorAllAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res registered = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_MON", ct).ConfigureAwait(false);
                    sm_stat removed = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_UNMON_ALL, Me(), static (v, w) => v.WriteTo(w), sm_stat.ReadFrom, "SM_UNMON_ALL", ct).ConfigureAwait(false);
                    V3Expect.True(removed.state == registered.state, "SM_UNMON_ALL must return the local state.");
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_UNMON_ALL, new byte[] { 0, 0, 0, 9, 1 }, "SM_UNMON_ALL truncated", ct).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static Task CrashAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res before = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_MON", ct).ConfigureAwait(false);
                    RpcMessageEnvelope crash = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_SIMU_CRASH, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(crash, accept_stat.SUCCESS, "SM_SIMU_CRASH");
                    V3Expect.True(crash.ProcedurePayload.Length == 0, "SM_SIMU_CRASH returns void.");
                    sm_stat_res after = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_MON, Monitor("peer.example", new byte[16]), static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_MON after crash", ct).ConfigureAwait(false);
                    V3Expect.True(after.state > before.state, "SM_SIMU_CRASH must advance the local state (before " + before.state + ", after " + after.state + ").");
                },
                cancellationToken);
        }

        private static Task StatAfterNotifyAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res before = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new sm_name { mon_name = "peer.example" }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_STAT", ct).ConfigureAwait(false);
                    byte[] payload = V3ComplianceRpc.Encode(new stat_chge { mon_name = "peer.example", state = 44 }, static (v, w) => v.WriteTo(w));
                    V3ComplianceRpc.ExpectAccepted(await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_NOTIFY, payload, ct).ConfigureAwait(false), accept_stat.SUCCESS, "SM_NOTIFY");
                    sm_stat_res after = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new sm_name { mon_name = "peer.example" }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_STAT after NOTIFY", ct).ConfigureAwait(false);
                    V3Expect.True(after.state == before.state, "SM_STAT must keep reporting the local state " + before.state + " after a peer notified state 44, got " + after.state + ".");
                },
                cancellationToken);
        }

        private static Task OddStateAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    sm_stat_res before = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new sm_name { mon_name = "peer.example" }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_STAT", ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_SIMU_CRASH, Array.Empty<byte>(), ct).ConfigureAwait(false), accept_stat.SUCCESS, "SM_SIMU_CRASH");
                    sm_stat_res after = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_STAT, new sm_name { mon_name = "peer.example" }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom, "SM_STAT after crash", ct).ConfigureAwait(false);
                    V3Expect.True(before.state % 2 == 1 && after.state % 2 == 1 && after.state == before.state + 2, "The running monitor's state must be odd and advance by two over a crash and recovery (before " + before.state + ", after " + after.state + ").");
                },
                cancellationToken);
        }

        private static Task NotifyAsync(CancellationToken cancellationToken)
        {
            return WithNsmAsync(
                async (server, nsm, ct) =>
                {
                    byte[] payload = V3ComplianceRpc.Encode(new stat_chge { mon_name = "peer.example", state = 3 }, static (v, w) => v.WriteTo(w));
                    RpcMessageEnvelope reply = await nsm.CallAsync((uint)SM_PROG_Program.Procedure_SM_VERS_SM_NOTIFY, payload, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "SM_NOTIFY");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "SM_NOTIFY returns void.");
                    await ExpectGarbageAsync(nsm, (uint)SM_PROG_Program.Procedure_SM_VERS_SM_NOTIFY, new byte[] { 0, 0, 0, 9, 1 }, "SM_NOTIFY truncated", ct).ConfigureAwait(false);
                },
                cancellationToken);
        }
    }
}
