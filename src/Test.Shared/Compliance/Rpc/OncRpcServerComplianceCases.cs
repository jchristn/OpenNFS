namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Server-side ONC RPC (RFC 5531) cases, each run against every listener of a server with NFSv3, MOUNT, NLM, NSM,
    /// NFSv4.0, NFSv4.1 and NFSv4.2 enabled.
    /// </summary>
    internal static class OncRpcServerComplianceCases
    {
        private const uint UnservedProgram = 100099;
        private const uint UnservedVersion = 99;
        private const uint UndefinedProcedure = 999;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.OncRpc;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "NullProcedureIsAnsweredOnEveryListener",
                    "NULL (procedure 0) with AUTH_NONE on every listener gets a REPLY with the call's xid, MSG_ACCEPTED SUCCESS, an AUTH_NONE verifier and no results (RFC 5531 9, 10.1, 12.1)",
                    new[] { "CALL_REPLY", "NULL_PROCEDURE", "AUTH_NONE" }, NullProcedureAsync),
                ComplianceCases.Server(p, "RpcVersionThreeGetsRpcMismatch",
                    "A call with rpcvers 3 gets MSG_DENIED RPC_MISMATCH with low 2 and high 2 on every listener, and the connection keeps serving calls (RFC 5531 9)",
                    new[] { "RPC_MISMATCH", "CALL_REPLY" }, RpcMismatchAsync, errors: new[] { "RPC_MISMATCH:RPC_MISMATCH" }),
                ComplianceCases.Server(p, "UnservedProgramGetsProgUnavail",
                    "A call for program 100099 gets MSG_ACCEPTED PROG_UNAVAIL with void reply data on every listener (RFC 5531 9)",
                    new[] { "PROG_UNAVAIL" }, ProgUnavailAsync, errors: new[] { "PROG_UNAVAIL:PROG_UNAVAIL" }),
                ComplianceCases.Server(p, "UnservedVersionGetsProgMismatchWithServedRange",
                    "A call for version 99 gets PROG_MISMATCH whose low..high range holds the served version and not 99, on every listener (RFC 5531 9)",
                    new[] { "PROG_MISMATCH" }, ProgMismatchAsync, errors: new[] { "PROG_MISMATCH:PROG_MISMATCH" }),
                ComplianceCases.Server(p, "UndefinedProcedureGetsProcUnavail",
                    "A call for procedure 999 gets PROC_UNAVAIL on every listener (RFC 5531 9)",
                    new[] { "PROC_UNAVAIL" }, ProcUnavailAsync, errors: new[] { "PROC_UNAVAIL:PROC_UNAVAIL" }),
                ComplianceCases.Server(p, "TruncatedArgumentsGetGarbageArgs",
                    "A procedure that takes arguments, called with 3 bytes of arguments, gets GARBAGE_ARGS on every listener (RFC 5531 9)",
                    new[] { "GARBAGE_ARGS" }, GarbageArgsAsync, errors: new[] { "GARBAGE_ARGS:GARBAGE_ARGS" }),
                ComplianceCases.Server(p, "AuthSysCallIsAcceptedWithNullVerifier",
                    "A NULL call with a well-formed AUTH_SYS credential is accepted with an AUTH_NONE verifier on every listener (RFC 5531 Appendix A, 10.1)",
                    new[] { "AUTH_SYS", "AUTH_NONE" }, AuthSysAcceptedAsync),
                ComplianceCases.Server(p, "MalformedAuthSysGetsBadCred",
                    "A call whose AUTH_SYS body does not decode as authsys_parms gets MSG_DENIED AUTH_ERROR AUTH_BADCRED on every listener (RFC 5531 9, Appendix A)",
                    new[] { "AUTH_SYS", "AUTH_ERROR" }, MalformedAuthSysAsync, errors: new[] { "AUTH_SYS:AUTH_BADCRED", "AUTH_ERROR:AUTH_BADCRED" }),
                ComplianceCases.Server(p, "UnknownFlavorIsRejected",
                    "A call with auth flavor 99 is rejected with MSG_DENIED AUTH_ERROR on every listener (RFC 5531 9)",
                    new[] { "AUTH_ERROR" }, UnknownFlavorAsync, errors: new[] { "AUTH_ERROR:AUTH_REJECTEDCRED" }),
                ComplianceCases.Server(p, "FragmentedCallIsReassembled",
                    "A NULL call split into 8-byte fragments, and one preceded by an empty non-final fragment, is reassembled and answered on every listener (RFC 5531 11)",
                    new[] { "RECORD_MARKING" }, RecordMarkingAsync),
                ComplianceCases.Server(p, "FailingExportProviderGetsSystemErr",
                    "MOUNT EXPORT over a host export provider that throws gets MSG_ACCEPTED SYSTEM_ERR (RFC 5531 9)",
                    new[] { "SYSTEM_ERR" }, SystemErrAsync, errors: new[] { "SYSTEM_ERR:SYSTEM_ERR" }),
            };
        }

        internal static Task<TransportTestServer> StartAllListenersAsync(CancellationToken cancellationToken)
        {
            return TransportTestServer.StartAsync(cancellationToken, enable41: true, enable42: true);
        }

        private static async Task ForEachListenerAsync(Func<RpcComplianceListener, RpcComplianceWire, string, Task> body, CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAllListenersAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            foreach (RpcComplianceListener listener in RpcComplianceListener.All)
            {
                try
                {
                    await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(listener.Port(server), cancellationToken).ConfigureAwait(false);
                    await body(listener, wire, listener.Name).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add(listener.Name + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }

        private static Task NullProcedureAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0001;
                    RpcMessageEnvelope reply = await wire.CallAsync(RpcMessageFactory.CreateCall(xid, listener.Program, listener.Version, 0), cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
                    RpcComplianceWire.RequireNullVerifier(reply, subject);
                    RpcComplianceWire.RequireEmptyPayload(reply, subject);
                },
                cancellationToken);
        }

        private static Task RpcMismatchAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0002;
                    byte[] message = RpcComplianceWire.EncodeWithRpcVersion(RpcMessageFactory.CreateCall(xid, listener.Program, listener.Version, 0), 3);
                    RpcMessageEnvelope reply = await wire.CallRawAsync(message, 32768, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    RpcComplianceWire.RequireRpcMismatch(reply, subject);
                    RpcMessageEnvelope after = await wire.CallAsync(RpcMessageFactory.CreateCall(xid + 1, listener.Program, listener.Version, 0), cancellationToken).ConfigureAwait(false);
                    TransportSuiteSupport.RequireAccepted(after, accept_stat.SUCCESS, subject + " NULL after RPC_MISMATCH");
                },
                cancellationToken);
        }

        private static Task ProgUnavailAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0003;
                    RpcMessageEnvelope reply = await wire.CallAsync(RpcMessageFactory.CreateCall(xid, UnservedProgram, 1, 0), cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.PROG_UNAVAIL, subject);
                    RpcComplianceWire.RequireNullVerifier(reply, subject);
                    RpcComplianceWire.RequireEmptyPayload(reply, subject);
                },
                cancellationToken);
        }

        private static Task ProgMismatchAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0004;
                    RpcMessageEnvelope reply = await wire.CallAsync(RpcMessageFactory.CreateCall(xid, listener.Program, UnservedVersion, 0), cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.PROG_MISMATCH, subject);
                    accepted_reply_reply_data_mismatch_info? info = reply.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
                    if (info is null || info.low > listener.Version || info.high < listener.Version || (UnservedVersion >= info.low && UnservedVersion <= info.high))
                    {
                        throw new InvalidOperationException(subject + ": PROG_MISMATCH range " + info?.low + ".." + info?.high + " must hold version "
                            + listener.Version + " and not " + UnservedVersion + ".");
                    }
                },
                cancellationToken);
        }

        private static Task ProcUnavailAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0005;
                    RpcMessageEnvelope reply = await wire.CallAsync(RpcMessageFactory.CreateCall(xid, listener.Program, listener.Version, UndefinedProcedure), cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.PROC_UNAVAIL, subject);
                    RpcComplianceWire.RequireEmptyPayload(reply, subject);
                },
                cancellationToken);
        }

        private static Task GarbageArgsAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0006;
                    RpcMessageEnvelope call = RpcMessageFactory.CreateCall(
                        xid,
                        listener.Program,
                        listener.Version,
                        listener.ArgumentProcedure,
                        credential: RpcAuthenticationCodec.CreateSystem(CreateAuthSys()),
                        procedurePayload: new byte[] { 0, 0, 1 });
                    RpcMessageEnvelope reply = await wire.CallAsync(call, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.GARBAGE_ARGS, subject);
                    RpcComplianceWire.RequireEmptyPayload(reply, subject);
                },
                cancellationToken);
        }

        private static Task AuthSysAcceptedAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0007;
                    RpcMessageEnvelope call = RpcMessageFactory.CreateCall(xid, listener.Program, listener.Version, 0, credential: RpcAuthenticationCodec.CreateSystem(CreateAuthSys()));
                    RpcMessageEnvelope reply = await wire.CallAsync(call, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
                    RpcComplianceWire.RequireNullVerifier(reply, subject);
                },
                cancellationToken);
        }

        private static Task MalformedAuthSysAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0008;

                    // stamp, then a machinename length of 4000 bytes with only 4 bytes following: not an authsys_parms.
                    byte[] body = new byte[] { 0, 0, 0, 1, 0, 0, 0x0F, 0xA0, 0x61, 0x62, 0x63, 0x64 };
                    byte[] message = RpcComplianceWire.EncodeWithCredential(xid, listener.Program, listener.Version, listener.ArgumentProcedure, (uint)auth_flavor.AUTH_SYS, body, Array.Empty<byte>());
                    RpcMessageEnvelope reply = await wire.CallRawAsync(message, 32768, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    RpcComplianceWire.RequireAuthError(reply, subject, auth_stat.AUTH_BADCRED);
                },
                cancellationToken);
        }

        private static Task UnknownFlavorAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_0009;
                    byte[] message = RpcComplianceWire.EncodeWithCredential(xid, listener.Program, listener.Version, listener.ArgumentProcedure, 99, Array.Empty<byte>(), Array.Empty<byte>());
                    RpcMessageEnvelope reply = await wire.CallRawAsync(message, 32768, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject);
                    RpcComplianceWire.RequireAuthError(reply, subject, auth_stat.AUTH_REJECTEDCRED);
                },
                cancellationToken);
        }

        private static Task RecordMarkingAsync(CancellationToken cancellationToken)
        {
            return ForEachListenerAsync(
                async (listener, wire, subject) =>
                {
                    uint xid = 0x5531_000A;
                    byte[] message = RpcMessageCodec.Encode(RpcMessageFactory.CreateCall(xid, listener.Program, listener.Version, 0, credential: RpcAuthenticationCodec.CreateSystem(CreateAuthSys())));
                    RpcMessageEnvelope reply = await wire.CallRawAsync(message, 8, cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid, subject + " (8-byte fragments)");
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject + " (8-byte fragments)");

                    message = RpcMessageCodec.Encode(RpcMessageFactory.CreateCall(xid + 1, listener.Program, listener.Version, 0));
                    byte[] framed = new byte[4 + 4 + message.Length];
                    framed[4] = 0x80;
                    framed[5] = (byte)(message.Length >> 16);
                    framed[6] = (byte)(message.Length >> 8);
                    framed[7] = (byte)message.Length;
                    message.CopyTo(framed, 8);
                    await wire.SendFramedAsync(framed, cancellationToken).ConfigureAwait(false);
                    reply = await wire.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                    RpcComplianceWire.RequireReplyTo(reply, xid + 1, subject + " (empty first fragment)");
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject + " (empty first fragment)");
                },
                cancellationToken);
        }

        private static async Task SystemErrAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceFailingExportServer server = await RpcComplianceFailingExportServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
            uint xid = 0x5531_000B;
            RpcMessageEnvelope reply = await wire.CallAsync(RpcMessageFactory.CreateCall(xid, 100005, 3, 5, credential: RpcAuthenticationCodec.CreateSystem(CreateAuthSys())), cancellationToken).ConfigureAwait(false);
            RpcComplianceWire.RequireReplyTo(reply, xid, "MOUNT EXPORT");
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SYSTEM_ERR, "MOUNT EXPORT with a throwing export provider");
            RpcComplianceWire.RequireEmptyPayload(reply, "MOUNT EXPORT");
        }

        internal static authsys_parms CreateAuthSys()
        {
            return new authsys_parms
            {
                stamp = 7,
                machinename = "compliance-client",
                uid = 1000,
                gid = 1000,
                gids = new uint[] { 1000, 27 },
            };
        }
    }
}
