namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using Touchstone.Core;

    /// <summary>
    /// Server-side RPCSEC_GSS (RFC 2203) cases: context creation, data exchange with each service, the error
    /// replies and silent discards of Section 5.3.3, and context destruction, on the MOUNT and NFSv3 listeners.
    /// </summary>
    internal static class RpcSecGssServerComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcSecGss;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "InitCompletesWithSeqWindowMicVerifier",
                    "RPCSEC_GSS_INIT on NULLPROC returns MSG_ACCEPTED SUCCESS with rpc_gss_init_res (non-NULL handle, GSS_S_COMPLETE, a non-zero seq_window, the mechanism token) and an RPCSEC_GSS verifier holding the MIC of seq_window, on MOUNT and NFSv3 (RFC 2203 5.2.2, 5.2.3.1)",
                    new[] { "RPCSEC_GSS_INIT" }, InitAsync),
                ComplianceCases.Server(p, "ContinueInitCompletesMultiRoundContext",
                    "An INIT answered with GSS_S_CONTINUE_NEEDED has a NULL verifier and a handle; CONTINUE_INIT with that handle completes it with the seq_window MIC and the same handle (RFC 2203 5.2.2, 5.2.3.1)",
                    new[] { "RPCSEC_GSS_INIT", "RPCSEC_GSS_CONTINUE_INIT" }, ContinueInitAsync),
                ComplianceCases.Server(p, "FailedCreationReturnsNullHandleAndToken",
                    "A token the mechanism rejects gives gss_major GSS_S_DEFECTIVE_TOKEN with a NULL handle and gss_token and a NULL verifier, and the handle cannot be used (RFC 2203 5.2.3.1)",
                    new[] { "RPCSEC_GSS_INIT" }, FailedCreationAsync),
                ComplianceCases.Server(p, "MalformedCreationRequestsAreRejected",
                    "INIT with RPCSEC_GSS version 2 gets AUTH_REJECTEDCRED; INIT with a handle, CONTINUE_INIT without one, an unknown gss_proc and an unknown service get AUTH_BADCRED (RFC 2203 5.1, 5.2.3.2, 5.3.3.3)",
                    new[] { "RPCSEC_GSS_INIT", "RPCSEC_GSS_CONTINUE_INIT" }, MalformedCreationAsync,
                    errors: new[] { "RPCSEC_GSS_INIT:AUTH_REJECTEDCRED", "RPCSEC_GSS_INIT:AUTH_BADCRED", "RPCSEC_GSS_CONTINUE_INIT:AUTH_BADCRED" }),
                ComplianceCases.Server(p, "DataWithServiceNoneIsAnsweredWithSequenceMic",
                    "RPCSEC_GSS_DATA with service none and a header MIC runs the procedure; the reply verifier is the MIC of seq_num and the results are plain, on MOUNT and NFSv3 (RFC 2203 5.3.1, 5.3.2.1, 5.3.3.2)",
                    new[] { "RPCSEC_GSS_DATA" }, cancellationToken => DataAsync(RpcSecGssService.None, cancellationToken)),
                ComplianceCases.Server(p, "DataWithIntegrityProtectsArgumentsAndResults",
                    "RPCSEC_GSS_DATA with integrity: rpc_gss_integ_data arguments are verified and the results come back as rpc_gss_integ_data with seq_num and the MIC (RFC 2203 5.3.2.2, 5.3.3.2)",
                    new[] { "RPCSEC_GSS_DATA", "INTEGRITY_SERVICE" }, cancellationToken => DataAsync(RpcSecGssService.Integrity, cancellationToken)),
                ComplianceCases.Server(p, "DataWithPrivacyProtectsArgumentsAndResults",
                    "RPCSEC_GSS_DATA with privacy: rpc_gss_priv_data arguments are unwrapped and the results come back wrapped with seq_num (RFC 2203 5.3.2.3, 5.3.3.2)",
                    new[] { "RPCSEC_GSS_DATA", "PRIVACY_SERVICE" }, cancellationToken => DataAsync(RpcSecGssService.Privacy, cancellationToken)),
                ComplianceCases.Server(p, "TamperedOrMissequencedArgumentsGetGarbageArgs",
                    "Integrity arguments with a bad checksum, privacy arguments that do not unwrap, and protected arguments whose seq_num differs from the credential's get GARBAGE_ARGS (RFC 2203 5.3.3.1, 5.3.3.4.2, 5.3.3.4.3)",
                    new[] { "RPCSEC_GSS_DATA", "INTEGRITY_SERVICE", "PRIVACY_SERVICE" }, TamperedArgumentsAsync, errors: new[] { "RPCSEC_GSS_DATA:GARBAGE_ARGS" }),
                ComplianceCases.Server(p, "DataCredentialProblemsAreRejected",
                    "DATA with an unknown handle or a header MIC that does not verify gets RPCSEC_GSS_CREDPROBLEM; seq_num above MAXSEQ gets RPCSEC_GSS_CTXPROBLEM; RPCSEC_GSS version 2 and an empty handle get AUTH_BADCRED (RFC 2203 5.3.3.3, 5.3.3.4.2)",
                    new[] { "RPCSEC_GSS_DATA" }, DataErrorsAsync,
                    errors: new[] { "RPCSEC_GSS_DATA:RPCSEC_GSS_CREDPROBLEM", "RPCSEC_GSS_DATA:RPCSEC_GSS_CTXPROBLEM", "RPCSEC_GSS_DATA:AUTH_BADCRED" }),
                ComplianceCases.Server(p, "ReplayedAndBelowWindowRequestsAreSilentlyDiscarded",
                    "A replayed seq_num and one below the window get no reply while the connection keeps serving; out-of-order numbers inside the window are accepted (RFC 2203 5.3.3.1)",
                    new[] { "RPCSEC_GSS_DATA", "SEQUENCE_WINDOW" }, DiscardAsync),
                ComplianceCases.Server(p, "DestroyAnswersAndDeletesTheContext",
                    "RPCSEC_GSS_DESTROY on NULLPROC with a valid seq_num and header MIC is answered like a data request and deletes the context, so its handle then gets RPCSEC_GSS_CREDPROBLEM (RFC 2203 5.4, 5.3.3.3)",
                    new[] { "RPCSEC_GSS_DESTROY" }, DestroyAsync, errors: new[] { "RPCSEC_GSS_DESTROY:RPCSEC_GSS_CREDPROBLEM" }),
                ComplianceCases.Server(p, "ContextTheMechanismForgotGetsCredProblem",
                    "Without DESTROY a context stays in the store; once the mechanism has forgotten it (as an aged-out Kerberos context), its calls get RPCSEC_GSS_CREDPROBLEM so the client re-creates it (RFC 2203 5.3.3.3, 5.4)",
                    new[] { "CONTEXT_CLEANUP" }, ForgottenContextAsync),
            };
        }

        private static async Task ForBothListenersAsync(Func<RpcComplianceWire, uint, uint, uint, RpcSecGssComplianceMechanism, string, Task> body, CancellationToken cancellationToken)
        {
            RpcSecGssComplianceMechanism mechanism = new RpcSecGssComplianceMechanism();
            await using RpcSecGssComplianceServer server = await RpcSecGssComplianceServer.StartAsync(mechanism, cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            uint[][] listeners = new uint[][]
            {
                new uint[] { (uint)server.MountPort, RpcSecGssComplianceClient.MountProgram, RpcSecGssComplianceClient.MountVersion, RpcSecGssComplianceClient.MountExport },
                new uint[] { (uint)server.NfsPort, RpcSecGssComplianceClient.NfsProgram, RpcSecGssComplianceClient.NfsVersion, 0 },
            };
            foreach (uint[] listener in listeners)
            {
                string name = listener[1] == RpcSecGssComplianceClient.MountProgram ? "MOUNTv3" : "NFSv3";
                try
                {
                    await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync((int)listener[0], cancellationToken).ConfigureAwait(false);
                    await body(wire, listener[1], listener[2], listener[3], mechanism, name).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add(name + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }

        private static Task InitAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                uint xid = RpcSecGssComplianceClient.NextXid();
                RpcMessageEnvelope reply = await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(xid, program, version, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "single"), cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireReplyTo(reply, xid, "INIT");
                TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "INIT");
                RpcSecGssInitResult result = RpcSecGssInitResultCodec.Read(reply.ProcedurePayload);

                // RFC 2203 Section 5.3.3.1: the server chooses seq_window ("based on the number of requests it expects to
                // process simultaneously"); no size is fixed, so only a usable (non-zero) window is required.
                Require(!result.ContextHandle.IsEmpty && result.MajorStatus == RpcSecGssMajorStatus.Complete && result.MinorStatus == 0 && result.SequenceWindow > 0 && Encoding.ASCII.GetString(result.Token.Span) == "done",
                    "rpc_gss_init_res was handle " + result.ContextHandle.Length + " bytes, gss_major " + result.MajorStatus + ", seq_window " + result.SequenceWindow);
                RpcSecGssComplianceClient.RequireMicVerifier(reply, result.ContextHandle.Span, RpcSecGssComplianceClient.EncodeUInt32(result.SequenceWindow), "INIT");
            }, cancellationToken);
        }

        private static Task ContinueInitAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                RpcMessageEnvelope first = await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "first"), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(first, accept_stat.SUCCESS, "INIT");
                RpcComplianceWire.RequireNullVerifier(first, "INIT answered with CONTINUE_NEEDED");
                RpcSecGssInitResult pending = RpcSecGssInitResultCodec.Read(first.ProcedurePayload);
                Require(pending.MajorStatus == RpcSecGssMajorStatus.ContinueNeeded && !pending.ContextHandle.IsEmpty && Encoding.ASCII.GetString(pending.Token.Span) == "more", "INIT did not ask to continue");
                RpcMessageEnvelope second = await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.ContinueInit, pending.ContextHandle, "second"), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(second, accept_stat.SUCCESS, "CONTINUE_INIT");
                RpcSecGssInitResult done = RpcSecGssInitResultCodec.Read(second.ProcedurePayload);
                Require(done.MajorStatus == RpcSecGssMajorStatus.Complete && done.ContextHandle.Span.SequenceEqual(pending.ContextHandle.Span), "CONTINUE_INIT did not complete the same handle");
                RpcSecGssComplianceClient.RequireMicVerifier(second, done.ContextHandle.Span, RpcSecGssComplianceClient.EncodeUInt32(done.SequenceWindow), "CONTINUE_INIT");
                RpcMessageEnvelope data = await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, done.ContextHandle, 1, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(data, accept_stat.SUCCESS, "NULL on the context CONTINUE_INIT completed");
            }, cancellationToken);
        }

        private static Task FailedCreationAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                RpcMessageEnvelope reply = await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "garbage"), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "INIT with a rejected token");
                RpcComplianceWire.RequireNullVerifier(reply, "failed INIT");
                RpcSecGssInitResult result = RpcSecGssInitResultCodec.Read(reply.ProcedurePayload);
                Require(result.MajorStatus == RpcSecGssMajorStatus.DefectiveToken && result.MinorStatus == 7 && result.ContextHandle.IsEmpty && result.Token.IsEmpty,
                    "a failed INIT returned gss_major " + result.MajorStatus + " with a " + result.ContextHandle.Length + "-byte handle and a " + result.Token.Length + "-byte token");
            }, cancellationToken);
        }

        private static Task MalformedCreationAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "single", gssVersion: 2), cancellationToken).ConfigureAwait(false),
                    "INIT with RPCSEC_GSS version 2", auth_stat.AUTH_REJECTEDCRED);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.Init, new byte[] { 1, 2, 3 }, "single"), cancellationToken).ConfigureAwait(false),
                    "INIT with a handle", auth_stat.AUTH_BADCRED);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateInitCall(RpcSecGssComplianceClient.NextXid(), program, version, RpcSecGssProcedure.ContinueInit, ReadOnlyMemory<byte>.Empty, "second"), cancellationToken).ConfigureAwait(false),
                    "CONTINUE_INIT without a handle", auth_stat.AUTH_BADCRED);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallRawAsync(RpcComplianceWire.EncodeWithCredential(RpcSecGssComplianceClient.NextXid(), program, version, 0, 6, RpcBindComplianceXdr.Words(1, 7, 0, 1, 0), Array.Empty<byte>()), 1 << 20, cancellationToken).ConfigureAwait(false),
                    "gss_proc 7", auth_stat.AUTH_BADCRED);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallRawAsync(RpcComplianceWire.EncodeWithCredential(RpcSecGssComplianceClient.NextXid(), program, version, 0, 6, RpcBindComplianceXdr.Words(1, 1, 0, 9, 0), Array.Empty<byte>()), 1 << 20, cancellationToken).ConfigureAwait(false),
                    "service 9", auth_stat.AUTH_BADCRED);
            }, cancellationToken);
        }

        private static Task DataAsync(RpcSecGssService service, CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                byte[] handle = await RpcSecGssComplianceClient.EstablishAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                uint xid = RpcSecGssComplianceClient.NextXid();
                RpcMessageEnvelope reply = await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(xid, program, version, procedure, handle, 5, service, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireReplyTo(reply, xid, "DATA");
                RpcSecGssComplianceClient.RequireMicVerifier(reply, handle, RpcSecGssComplianceClient.EncodeUInt32(5), "DATA");
                byte[] results = RpcSecGssComplianceClient.Unprotect(reply, handle, service, 5, "DATA " + service);
                if (procedure == RpcSecGssComplianceClient.MountExport)
                {
                    // exports: one entry for /data with no groups, then the end of the list.
                    Require(results.Length > 8 && results[3] == 1, "MOUNT EXPORT under " + service + " did not return the export list");
                }
                else
                {
                    Require(results.Length == 0, "NULL under " + service + " returned " + results.Length + " result bytes");
                }

                RpcMessageEnvelope again = await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 6, service, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                RpcSecGssComplianceClient.RequireMicVerifier(again, handle, RpcSecGssComplianceClient.EncodeUInt32(6), "the next DATA");
            }, cancellationToken);
        }

        private static Task TamperedArgumentsAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                byte[] handle = await RpcSecGssComplianceClient.EstablishAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                byte[] sequenced = RpcSecGssComplianceClient.Sequenced(1, Array.Empty<byte>());
                byte[] badChecksum = RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(sequenced, new byte[16]));
                await RequireGarbageAsync(wire, program, version, handle, 1, RpcSecGssService.Integrity, badChecksum, "integrity arguments with a bad checksum", cancellationToken).ConfigureAwait(false);
                byte[] badWrap = RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(new byte[20]));
                await RequireGarbageAsync(wire, program, version, handle, 2, RpcSecGssService.Privacy, badWrap, "privacy arguments that do not unwrap", cancellationToken).ConfigureAwait(false);
                foreach (RpcSecGssService service in new[] { RpcSecGssService.Integrity, RpcSecGssService.Privacy })
                {
                    uint sequenceNumber = service == RpcSecGssService.Integrity ? 3u : 4u;
                    RpcMessageEnvelope call = RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, sequenceNumber, service, Array.Empty<byte>(), bodySequenceNumber: 99);
                    RpcMessageEnvelope reply = await wire.CallAsync(call, cancellationToken).ConfigureAwait(false);
                    TransportSuiteSupport.RequireAccepted(reply, accept_stat.GARBAGE_ARGS, service + " arguments whose seq_num is not the credential's");
                    RpcSecGssComplianceClient.RequireMicVerifier(reply, handle, RpcSecGssComplianceClient.EncodeUInt32(sequenceNumber), "GARBAGE_ARGS reply");
                }
            }, cancellationToken);
        }

        private static async Task RequireGarbageAsync(RpcComplianceWire wire, uint program, uint version, byte[] handle, uint sequenceNumber, RpcSecGssService service, byte[] payload, string subject, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope template = RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, sequenceNumber, service, Array.Empty<byte>());
            RpcMessageEnvelope call = new RpcMessageEnvelope(template.Header, payload);
            RpcMessageEnvelope reply = await wire.CallAsync(call, cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.GARBAGE_ARGS, subject);
        }

        private static Task DataErrorsAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                byte[] handle = await RpcSecGssComplianceClient.EstablishAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, Encoding.ASCII.GetBytes("no-such-context"), 1, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA with an unknown handle", auth_stat.RPCSEC_GSS_CREDPROBLEM);
                RpcMessageEnvelope signed = RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 2, RpcSecGssService.None, Array.Empty<byte>());
                RpcMessageEnvelope badMic = RpcMessageFactory.CreateCall(signed.Header.xid, program, version, 0, signed.Header.body!.cbody!.cred, RpcSecGssVerifierCodec.WriteCallVerifier(new byte[16]));
                RpcComplianceWire.RequireAuthError(await wire.CallAsync(badMic, cancellationToken).ConfigureAwait(false), "DATA whose header MIC does not verify", auth_stat.RPCSEC_GSS_CREDPROBLEM);
                RpcMessageEnvelope noVerifier = RpcMessageFactory.CreateCall(signed.Header.xid + 1, program, version, 0, signed.Header.body.cbody.cred, RpcAuthenticationCodec.CreateNone());
                RpcComplianceWire.RequireAuthError(await wire.CallAsync(noVerifier, cancellationToken).ConfigureAwait(false), "DATA with an AUTH_NONE verifier", auth_stat.RPCSEC_GSS_CREDPROBLEM);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 0x80000000u, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA with seq_num above MAXSEQ", auth_stat.RPCSEC_GSS_CTXPROBLEM);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 3, RpcSecGssService.None, Array.Empty<byte>(), gssVersion: 2), cancellationToken).ConfigureAwait(false),
                    "DATA with RPCSEC_GSS version 2", auth_stat.AUTH_BADCRED);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, ReadOnlyMemory<byte>.Empty, 4, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA with an empty handle", auth_stat.AUTH_BADCRED);
                TransportSuiteSupport.RequireAccepted(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 5, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    accept_stat.SUCCESS, "a good DATA after the rejected ones");
            }, cancellationToken);
        }

        private static Task DiscardAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                // RFC 2203 Section 5.3.3.1: the window is the seq_window the server advertised in rpc_gss_init_res
                // (Section 5.2.3.1), starting with the highest sequence number seen.
                RpcSecGssInitResult context = await RpcSecGssComplianceClient.EstablishContextAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                byte[] handle = context.ContextHandle.ToArray();
                uint window = context.SequenceWindow;
                uint highest = window + 100U;
                uint inside = highest - (window / 2U);
                uint below = highest - window;
                await RequireDataAcceptedAsync(wire, program, version, handle, highest, cancellationToken).ConfigureAwait(false);
                await RequireDataAcceptedAsync(wire, program, version, handle, inside, cancellationToken).ConfigureAwait(false);
                await RequireDiscardedAsync(wire, program, version, handle, highest, "a replay of seq_num " + highest, cancellationToken).ConfigureAwait(false);
                await RequireDiscardedAsync(wire, program, version, handle, inside, "a replay of seq_num " + inside, cancellationToken).ConfigureAwait(false);
                await RequireDiscardedAsync(wire, program, version, handle, below, "seq_num " + below + ", below the " + window + "-wide window ending at " + highest, cancellationToken).ConfigureAwait(false);
                if (below + 1U != inside)
                {
                    await RequireDataAcceptedAsync(wire, program, version, handle, below + 1U, cancellationToken).ConfigureAwait(false);
                }
            }, cancellationToken);
        }

        private static async Task RequireDataAcceptedAsync(RpcComplianceWire wire, uint program, uint version, byte[] handle, uint sequenceNumber, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, sequenceNumber, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "DATA with seq_num " + sequenceNumber);
        }

        private static async Task RequireDiscardedAsync(RpcComplianceWire wire, uint program, uint version, byte[] handle, uint sequenceNumber, string subject, CancellationToken cancellationToken)
        {
            uint discardedXid = RpcSecGssComplianceClient.NextXid();
            await RpcSecGssComplianceClient.SendAsync(wire, RpcSecGssComplianceClient.CreateDataCall(discardedXid, program, version, 0, handle, sequenceNumber, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);

            // An AUTH_NONE NULL right behind it: the first reply on the connection must be for this call.
            uint probeXid = RpcSecGssComplianceClient.NextXid();
            await RpcSecGssComplianceClient.SendAsync(wire, TransportSuiteSupport.CreateNullCall(probeXid, program, version), cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await wire.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            Require(reply.Header.xid == probeXid, subject + " was answered (xid " + reply.Header.xid + ") instead of discarded");
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "the NULL behind " + subject);
        }

        private static Task DestroyAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                byte[] handle = await RpcSecGssComplianceClient.EstablishAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                int deletedBefore = mechanism.DeletedContexts;
                uint xid = RpcSecGssComplianceClient.NextXid();
                RpcMessageEnvelope reply = await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(xid, program, version, 0, handle, 1, RpcSecGssService.None, Array.Empty<byte>(), gssProcedure: RpcSecGssProcedure.Destroy), cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireReplyTo(reply, xid, "DESTROY");
                TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "DESTROY");
                RpcSecGssComplianceClient.RequireMicVerifier(reply, handle, RpcSecGssComplianceClient.EncodeUInt32(1), "DESTROY");
                RpcComplianceWire.RequireEmptyPayload(reply, "DESTROY");
                Require(mechanism.DeletedContexts == deletedBefore + 1, "DESTROY did not delete the mechanism context");
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 2, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA on a destroyed context", auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }, cancellationToken);
        }

        private static Task ForgottenContextAsync(CancellationToken cancellationToken)
        {
            return ForBothListenersAsync(async (wire, program, version, procedure, mechanism, name) =>
            {
                byte[] handle = await RpcSecGssComplianceClient.EstablishAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
                await RequireDataAcceptedAsync(wire, program, version, handle, 1, cancellationToken).ConfigureAwait(false);
                await mechanism.DeleteSecurityContextAsync(handle, cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(RpcSecGssComplianceClient.CreateDataCall(RpcSecGssComplianceClient.NextXid(), program, version, 0, handle, 2, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA on a context the mechanism forgot", auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }, cancellationToken);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message + ".");
            }
        }
    }
}
