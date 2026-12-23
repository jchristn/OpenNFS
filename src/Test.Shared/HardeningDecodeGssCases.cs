namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Decode-hardening cases for RPCSEC_GSS (RFC 2203): credential framing, integrity and privacy bodies, and the INIT
    /// arguments, both against <see cref="RpcSecGssCallProcessor"/> directly and through the NFSv3 dispatcher.
    /// </summary>
    internal static class HardeningDecodeGssCases
    {
        private const uint ProcedureData = 0U;
        private const uint ProcedureInit = 1U;
        private const uint ServiceNone = 1U;
        private const uint ServiceIntegrity = 2U;
        private const uint ServicePrivacy = 3U;

        internal static async Task CredentialFramingIsBadCredAsync(CancellationToken cancellationToken)
        {
            GssFixture fixture = new GssFixture();
            byte[] valid = EncodeCredential(1U, ProcedureData, 1U, ServiceNone, HardeningDecodeGssMechanism.ContextHandle);

            // Every truncation of a valid credential body (RFC 2203 Section 5: rpc_gss_cred_t), and a body with trailing bytes.
            for (int length = 0; length < valid.Length; length++)
            {
                await fixture.ExpectDeniedAsync(valid.AsSpan(0, length).ToArray(), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "credential truncated to " + length + " bytes", cancellationToken).ConfigureAwait(false);
            }

            byte[] trailing = new byte[valid.Length + 4];
            valid.CopyTo(trailing, 0);
            await fixture.ExpectDeniedAsync(trailing, Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "credential with four trailing bytes", cancellationToken).ConfigureAwait(false);

            // RFC 2203 Section 5.3.3.3: a version other than RPCSEC_GSS_VERS_1, an unknown gss_proc or service, or a
            // handle length past the body are credential problems: AUTH_BADCRED.
            await fixture.ExpectDeniedAsync(EncodeCredential(2U, ProcedureData, 1U, ServiceNone, HardeningDecodeGssMechanism.ContextHandle), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "version 2", cancellationToken).ConfigureAwait(false);
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, 4U, 1U, ServiceNone, HardeningDecodeGssMechanism.ContextHandle), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "gss_proc 4", cancellationToken).ConfigureAwait(false);
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, 0xFFFFFFFFU, 1U, ServiceNone, HardeningDecodeGssMechanism.ContextHandle), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "gss_proc 0xFFFFFFFF", cancellationToken).ConfigureAwait(false);
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, ProcedureData, 1U, 0U, HardeningDecodeGssMechanism.ContextHandle), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "service 0", cancellationToken).ConfigureAwait(false);
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, ProcedureData, 1U, 4U, HardeningDecodeGssMechanism.ContextHandle), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "service 4", cancellationToken).ConfigureAwait(false);
            XdrWriter hugeHandle = new XdrWriter();
            hugeHandle.WriteUInt32(1U);
            hugeHandle.WriteUInt32(ProcedureData);
            hugeHandle.WriteUInt32(1U);
            hugeHandle.WriteUInt32(ServiceNone);
            hugeHandle.WriteUInt32(0xFFFFFFFFU);
            await fixture.ExpectDeniedAsync(hugeHandle.ToArray(), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "handle length 0xFFFFFFFF", cancellationToken).ConfigureAwait(false);
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, ProcedureInit, 0U, ServiceNone, new byte[] { 1 }), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "INIT with a handle", cancellationToken).ConfigureAwait(false);

            // A handle that names no context: "no context" is RPCSEC_GSS_CREDPROBLEM (RFC 2203 Section 5.3.3.3).
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, ProcedureData, 1U, ServiceNone, new byte[] { 9, 9, 9 }), Array.Empty<byte>(), auth_stat.RPCSEC_GSS_CREDPROBLEM, "unknown handle", cancellationToken).ConfigureAwait(false);
            // RFC 2203 5.2.3.1: every handle the server issues is non-NULL, so an empty one is a malformed credential
            // (AUTH_BADCRED), not a context the server lost (RPCSEC_GSS_CREDPROBLEM, 5.3.3.3).
            await fixture.ExpectDeniedAsync(EncodeCredential(1U, ProcedureData, 1U, ServiceNone, Array.Empty<byte>()), Array.Empty<byte>(), auth_stat.AUTH_BADCRED, "DATA with an empty handle", cancellationToken).ConfigureAwait(false);
        }

        internal static async Task IntegrityAndPrivacyBodiesAsync(CancellationToken cancellationToken)
        {
            GssFixture fixture = new GssFixture();
            byte[] arguments = Encoding.ASCII.GetBytes("procedure-arguments!");

            // Valid bodies: the dispatcher receives the arguments with the sequence number removed.
            uint sequence = 1U;
            await fixture.ExpectArgumentsAsync(ServiceIntegrity, sequence, EncodeIntegrity(sequence, arguments, null), arguments, "valid integrity body", cancellationToken).ConfigureAwait(false);
            sequence++;
            await fixture.ExpectArgumentsAsync(ServicePrivacy, sequence, EncodePrivacy(sequence, arguments, false), arguments, "valid privacy body", cancellationToken).ConfigureAwait(false);
            sequence++;
            await fixture.ExpectArgumentsAsync(ServiceNone, sequence, arguments, arguments, "service none", cancellationToken).ConfigureAwait(false);

            // RFC 2203 Section 5.3.3.4: a body that does not decode, a MIC that does not verify, an unwrap failure, or a
            // sequence number that is not the credential's is GARBAGE_ARGS.
            List<KeyValuePair<string, Func<uint, byte[]>>> badIntegrity = new List<KeyValuePair<string, Func<uint, byte[]>>>
            {
                new KeyValuePair<string, Func<uint, byte[]>>("empty integrity body", seq => Array.Empty<byte>()),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity body truncated by one byte", seq => Truncate(EncodeIntegrity(seq, arguments, null))),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity body with trailing bytes", seq => Concat(EncodeIntegrity(seq, arguments, null), new byte[4])),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity databody length 0x7FFFFFFF", seq => new byte[] { 0x7F, 0xFF, 0xFF, 0xFF }),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity body with a forged MIC", seq => EncodeIntegrity(seq, arguments, new byte[HardeningDecodeGssMechanism.MicLength])),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity body with another sequence number", seq => EncodeIntegrity(seq + 1000U, arguments, null)),
                new KeyValuePair<string, Func<uint, byte[]>>("integrity databody shorter than a sequence number", seq => EncodeRawIntegrity(new byte[] { 1, 2 })),
            };

            foreach (KeyValuePair<string, Func<uint, byte[]>> item in badIntegrity)
            {
                sequence++;
                await fixture.ExpectGarbageAsync(ServiceIntegrity, sequence, item.Value(sequence), item.Key, cancellationToken).ConfigureAwait(false);
            }

            List<KeyValuePair<string, Func<uint, byte[]>>> badPrivacy = new List<KeyValuePair<string, Func<uint, byte[]>>>
            {
                new KeyValuePair<string, Func<uint, byte[]>>("empty privacy body", seq => Array.Empty<byte>()),
                new KeyValuePair<string, Func<uint, byte[]>>("privacy body truncated by one byte", seq => Truncate(EncodePrivacy(seq, arguments, false))),
                new KeyValuePair<string, Func<uint, byte[]>>("privacy body with trailing bytes", seq => Concat(EncodePrivacy(seq, arguments, false), new byte[4])),
                new KeyValuePair<string, Func<uint, byte[]>>("privacy body that does not unwrap", seq => EncodePrivacy(seq, arguments, true)),
                new KeyValuePair<string, Func<uint, byte[]>>("privacy body with another sequence number", seq => EncodePrivacy(seq + 1000U, arguments, false)),
                new KeyValuePair<string, Func<uint, byte[]>>("privacy plaintext shorter than a sequence number", seq => EncodeRawPrivacy(HardeningDecodeGssMechanism.Wrap(new byte[] { 1 }))),
            };

            foreach (KeyValuePair<string, Func<uint, byte[]>> item in badPrivacy)
            {
                sequence++;
                await fixture.ExpectGarbageAsync(ServicePrivacy, sequence, item.Value(sequence), item.Key, cancellationToken).ConfigureAwait(false);
            }
        }

        internal static async Task InitArgumentsAreValidatedAsync(CancellationToken cancellationToken)
        {
            GssFixture fixture = new GssFixture();
            byte[] init = EncodeCredential(1U, ProcedureInit, 0U, ServiceNone, Array.Empty<byte>());

            XdrWriter token = new XdrWriter();
            token.WriteVariableOpaque(new byte[] { 1, 2, 3 });
            RpcSecGssCallDisposition accepted = await fixture.ProcessAsync(init, token.ToArray(), cancellationToken).ConfigureAwait(false);
            if (accepted.ContinueProcessing || HardeningDecodeHarness.GetAcceptStatus(accepted.Reply!) != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("RPCSEC_GSS_INIT with a well-formed token must get an rpc_gss_init_res reply.");
            }

            // RFC 2203 Section 5.2.2: the arguments are rpc_gss_init_arg, one opaque token.
            List<KeyValuePair<string, byte[]>> bad = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("no arguments", Array.Empty<byte>()),
                new KeyValuePair<string, byte[]>("token length 0x7FFFFFFF", new byte[] { 0x7F, 0xFF, 0xFF, 0xFF }),
                new KeyValuePair<string, byte[]>("token with trailing bytes", Concat(token.ToArray(), new byte[4])),
                new KeyValuePair<string, byte[]>("two bytes", new byte[] { 0, 0 }),
            };

            foreach (KeyValuePair<string, byte[]> item in bad)
            {
                RpcSecGssCallDisposition disposition = await fixture.ProcessAsync(init, item.Value, cancellationToken).ConfigureAwait(false);
                if (disposition.ContinueProcessing || HardeningDecodeHarness.GetAcceptStatus(disposition.Reply!) != accept_stat.GARBAGE_ARGS)
                {
                    throw new InvalidOperationException(
                        "RPCSEC_GSS_INIT with " + item.Key + " must get GARBAGE_ARGS (RFC 5531 Section 9), got "
                        + (disposition.ContinueProcessing ? "dispatch" : HardeningDecodeHarness.Describe(disposition.Reply!)) + ".");
                }
            }
        }

        internal static async Task FuzzCredentialsAsync(CancellationToken cancellationToken)
        {
            // Mutated RPCSEC_GSS credentials and bodies, directly against the call processor and through the NFSv3
            // dispatcher of a server with a mechanism registered: never an exception or SYSTEM_ERR, and only the replies
            // RFC 2203 Section 5.3.3.3 and 5.3.3.4 allow.
            const string Target = "gss";
            Random random = FuzzSettings.CreateRandom(Target);
            int iterations = FuzzSettings.Iterations;
            HardeningDecodeFuzzReport report = new HardeningDecodeFuzzReport(Target);
            Stopwatch stopwatch = Stopwatch.StartNew();
            GssFixture sharedFixture = new GssFixture();
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(new DictionaryNfsFileSystem(new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase) { [HardeningDecodeHarness.ExportRoot] = NfsPathKind.Directory }, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)))
                .AddExport("/", HardeningDecodeHarness.ExportRoot)
                .UseRpcSecGssMechanism(new HardeningDecodeGssMechanism())
                .Build();
            Nfs3ProcedureDispatcher nfs3 = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            uint sequence = 0U;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sequence++;
                uint procedure = random.Next(8) == 0 ? (uint)random.Next(0, 6) : (random.Next(4) == 0 ? ProcedureInit : ProcedureData);
                uint service = random.Next(10) == 0 ? (uint)random.Next(0, 6) : (uint)random.Next(1, 4);
                byte[] handle = procedure == ProcedureInit ? Array.Empty<byte>() : HardeningDecodeGssMechanism.ContextHandle;
                byte[] credential = EncodeCredential(1U, procedure, sequence, service, handle);
                byte[] arguments = Encoding.ASCII.GetBytes("args" + iteration);
                byte[] body;
                if (procedure == ProcedureInit)
                {
                    XdrWriter writer = new XdrWriter();
                    writer.WriteVariableOpaque(arguments);
                    body = writer.ToArray();
                }
                else
                {
                    body = service == ServiceIntegrity ? EncodeIntegrity(sequence, arguments, null) : service == ServicePrivacy ? EncodePrivacy(sequence, arguments, false) : arguments;
                }

                StringBuilder mutation = new StringBuilder();
                bool mutateCredential = random.Next(2) == 0;
                byte[] mutatedCredential = mutateCredential ? HardeningDecodeMutator.Mutate(credential, random, 0, mutation) : credential;
                mutation.Append(mutateCredential ? " (credential)" : string.Empty);
                byte[] mutatedBody = mutateCredential ? body : HardeningDecodeMutator.Mutate(body, random, 0, mutation);
                string context = Target + " seed " + FuzzSettings.Seed + " iteration " + iteration + " proc " + procedure + " service " + service
                    + " mutation " + mutation + " cred " + HardeningDecodeMutator.Hex(mutatedCredential, 64) + " body " + HardeningDecodeMutator.Hex(mutatedBody, 64);

                // A mutated credential can carry a sequence number far ahead and move the window past the later calls, so
                // it gets a context of its own.
                GssFixture fixture = mutateCredential ? new GssFixture() : sharedFixture;
                RpcSecGssCallDisposition disposition;
                try
                {
                    disposition = await fixture.ProcessAsync(mutatedCredential, mutatedBody, cancellationToken)
                        .WaitAsync(HardeningDecodeHarness.CallTimeout, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException(
                        "RpcSecGssCallProcessor threw " + exception.GetType().Name + " or hung (the connection loop would answer SYSTEM_ERR): " + context,
                        exception);
                }

                CheckDisposition(disposition, context);
                report.Record(!mutateCredential, DescribeOutcome(disposition));

                RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                    xid: 0x47000000U + (uint)iteration,
                    program: 100003U,
                    version: 3U,
                    procedure: 0U,
                    credential: new opaque_auth { flavor = auth_flavor.RPCSEC_GSS, body = mutatedCredential },
                    verifier: RpcAuthenticationCodec.CreateNone(),
                    procedurePayload: mutatedBody);
                RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => nfs3.DispatchAsync(request, token), context + " (NFSv3)", cancellationToken).ConfigureAwait(false);
                CheckReply(reply, context + " (NFSv3)");

                // The NFSv4 listeners take no RPCSEC_GSS mechanism here: a GSS credential must still get an RPC-level answer.
                for (uint minor = 0U; minor <= 2U; minor++)
                {
                    RpcMessageEnvelope v4Request = RpcMessageFactory.CreateCall(
                        xid: 0x47100000U + (uint)iteration,
                        program: 100003U,
                        version: 4U,
                        procedure: (uint)random.Next(2),
                        credential: new opaque_auth { flavor = auth_flavor.RPCSEC_GSS, body = mutatedCredential },
                        verifier: RpcAuthenticationCodec.CreateNone(),
                        procedurePayload: mutatedBody);
                    Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch = HardeningDecodeCompoundSession.CreateDispatch(harness, minor);
                    RpcMessageEnvelope v4Reply = await HardeningDecodeHarness.CallAsync(token => dispatch(v4Request, token), context + " (NFSv4." + minor + ")", cancellationToken).ConfigureAwait(false);
                    if (v4Reply.Header.xid != v4Request.Header.xid)
                    {
                        throw new InvalidOperationException("The NFSv4." + minor + " reply xid does not match: " + context);
                    }

                    if (HardeningDecodeHarness.GetAcceptStatus(v4Reply) == accept_stat.SYSTEM_ERR)
                    {
                        throw new InvalidOperationException("NFSv4." + minor + " answered an RPCSEC_GSS call with SYSTEM_ERR: " + context);
                    }
                }
            }

            report.Finish(iterations, stopwatch.Elapsed);
        }

        private static string DescribeOutcome(RpcSecGssCallDisposition disposition)
        {
            if (disposition.IsDiscarded)
            {
                return "discarded";
            }

            if (disposition.ContinueProcessing)
            {
                return disposition.HasProcedurePayload ? "dispatch-unwrapped" : "dispatch";
            }

            reply_body? body = disposition.Reply!.Header.body?.rbody;
            return body?.stat == reply_stat.MSG_DENIED
                ? "denied " + body.rreply?.stat_value
                : HardeningDecodeHarness.GetAcceptStatus(disposition.Reply!)?.ToString() ?? "unknown";
        }

        private static void CheckDisposition(RpcSecGssCallDisposition disposition, string context)
        {
            // RFC 2203 Section 5.3.3.1: a replayed or below-window sequence number is dropped without a reply.
            if (disposition.ContinueProcessing || disposition.IsDiscarded)
            {
                return;
            }

            CheckReply(disposition.Reply!, context);
        }

        private static void CheckReply(RpcMessageEnvelope reply, string context)
        {
            reply_body? body = reply.Header.body?.rbody;
            if (body?.stat == reply_stat.MSG_DENIED)
            {
                auth_stat? why = body.rreply?.stat_value;
                if (why != auth_stat.AUTH_BADCRED && why != auth_stat.AUTH_REJECTEDCRED && why != auth_stat.RPCSEC_GSS_CTXPROBLEM && why != auth_stat.RPCSEC_GSS_CREDPROBLEM && why != auth_stat.AUTH_TOOWEAK)
                {
                    throw new InvalidOperationException("RPCSEC_GSS rejection " + HardeningDecodeHarness.Describe(reply) + " is not one RFC 2203 Section 5.3.3.3 allows: " + context);
                }

                return;
            }

            accept_stat? status = HardeningDecodeHarness.GetAcceptStatus(reply);
            if (status != accept_stat.SUCCESS && status != accept_stat.GARBAGE_ARGS)
            {
                throw new InvalidOperationException("RPCSEC_GSS call got " + HardeningDecodeHarness.Describe(reply) + "; only SUCCESS or GARBAGE_ARGS fit: " + context);
            }
        }

        private static byte[] Truncate(byte[] value)
        {
            return value.AsSpan(0, value.Length - 1).ToArray();
        }

        private static byte[] EncodeCredential(uint version, uint procedure, uint sequence, uint service, byte[] handle)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(version);
            writer.WriteUInt32(procedure);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32(service);
            writer.WriteVariableOpaque(handle);
            return writer.ToArray();
        }

        private static byte[] Sequenced(uint sequence, byte[] arguments)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(sequence);
            writer.WriteFixedOpaque(arguments);
            byte[] padded = writer.ToArray();
            return padded.AsSpan(0, 4 + arguments.Length).ToArray();
        }

        private static byte[] EncodeIntegrity(uint sequence, byte[] arguments, byte[]? checksum)
        {
            byte[] databody = Sequenced(sequence, arguments);
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(databody);
            writer.WriteVariableOpaque(checksum ?? HardeningDecodeGssMechanism.Mic(databody));
            return writer.ToArray();
        }

        private static byte[] EncodeRawIntegrity(byte[] databody)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(databody);
            writer.WriteVariableOpaque(HardeningDecodeGssMechanism.Mic(databody));
            return writer.ToArray();
        }

        private static byte[] EncodePrivacy(uint sequence, byte[] arguments, bool corrupt)
        {
            byte[] wrapped = HardeningDecodeGssMechanism.Wrap(Sequenced(sequence, arguments));
            if (corrupt)
            {
                wrapped[0] ^= 0x01;
            }

            return EncodeRawPrivacy(wrapped);
        }

        private static byte[] EncodeRawPrivacy(byte[] wrapped)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(wrapped);
            return writer.ToArray();
        }

        private static byte[] Concat(byte[] first, byte[] second)
        {
            byte[] result = new byte[first.Length + second.Length];
            first.CopyTo(result, 0);
            second.CopyTo(result, first.Length);
            return result;
        }

        /// <summary>
        /// An authenticator over a context store holding the fake mechanism's context, and the call processor around it.
        /// </summary>
        private sealed class GssFixture
        {
            private readonly RpcSecGssAuthenticator _Authenticator;
            private readonly HardeningDecodeGssMechanism _Mechanism = new HardeningDecodeGssMechanism();
            private uint _NextXid = 0x47530000U;

            internal GssFixture()
            {
                RpcSecGssInMemoryContextStore store = new RpcSecGssInMemoryContextStore();
                store.Register(new RpcSecGssContext(
                    HardeningDecodeGssMechanism.ContextHandle,
                    RpcSecGssMechanismName.KerberosV5,
                    "hardening@EXAMPLE",
                    new RpcSecGssSequenceWindow(RpcSecGssProtocolConstants.DefaultSequenceWindowSize)));
                _Authenticator = new RpcSecGssAuthenticator(store, isMechanismRegistered: true);
            }

            internal RpcMessageEnvelope? LastRequest { get; private set; }

            internal RpcSecGssCallDisposition? LastDisposition { get; private set; }

            internal async Task<RpcSecGssCallDisposition> ProcessAsync(byte[] credential, byte[] payload, CancellationToken cancellationToken)
            {
                RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                    xid: _NextXid++,
                    program: 100003U,
                    version: 3U,
                    procedure: 0U,
                    credential: new opaque_auth { flavor = auth_flavor.RPCSEC_GSS, body = credential },
                    verifier: RpcAuthenticationCodec.CreateNone(),
                    procedurePayload: payload);

                // RFC 2203 Section 5.3.1: every request but a creation request carries the checksum of its header.
                bool isCreation = credential.Length >= 8 && (credential[7] == ProcedureInit || credential[7] == 2U) && credential[4] == 0 && credential[5] == 0 && credential[6] == 0;
                if (!isCreation)
                {
                    request.Header.body!.cbody!.verf = new opaque_auth
                    {
                        flavor = auth_flavor.RPCSEC_GSS,
                        body = HardeningDecodeGssMechanism.Mic(RpcSecGssVerifierCodec.WriteCallHeaderChecksumInput(request.Header)),
                    };
                }

                LastRequest = request;
                RpcSecGssCallDisposition disposition = await RpcSecGssCallProcessor.ProcessAsync(request, _Authenticator, _Mechanism, cancellationToken).ConfigureAwait(false);
                LastDisposition = disposition;
                return disposition;
            }

            internal async Task ExpectDeniedAsync(byte[] credential, byte[] payload, auth_stat expected, string context, CancellationToken cancellationToken)
            {
                RpcSecGssCallDisposition disposition = await ProcessAsync(credential, payload, cancellationToken).ConfigureAwait(false);
                auth_stat? actual = disposition.Reply?.Header.body?.rbody?.rreply?.stat_value;
                if (disposition.ContinueProcessing || disposition.Reply!.Header.body?.rbody?.stat != reply_stat.MSG_DENIED || actual != expected)
                {
                    throw new InvalidOperationException(
                        "RPCSEC_GSS " + context + " must be MSG_DENIED " + expected + " (RFC 2203 Section 5.3.3.3), got "
                        + (disposition.ContinueProcessing ? "dispatch" : HardeningDecodeHarness.Describe(disposition.Reply!)) + ".");
                }
            }

            internal async Task ExpectArgumentsAsync(uint service, uint sequence, byte[] payload, byte[] expected, string context, CancellationToken cancellationToken)
            {
                RpcSecGssCallDisposition disposition = await ProcessAsync(EncodeCredential(1U, ProcedureData, sequence, service, HardeningDecodeGssMechanism.ContextHandle), payload, cancellationToken).ConfigureAwait(false);
                if (!disposition.ContinueProcessing)
                {
                    throw new InvalidOperationException("RPCSEC_GSS " + context + " must reach dispatch, got " + HardeningDecodeHarness.Describe(disposition.Reply!) + ".");
                }

                RpcMessageEnvelope dispatched = disposition.ApplyTo(LastRequest!);
                if (!dispatched.ProcedurePayload.Span.SequenceEqual(expected))
                {
                    throw new InvalidOperationException(
                        "RPCSEC_GSS " + context + " must dispatch the procedure arguments (RFC 2203 Section 5.3.2), got "
                        + HardeningDecodeMutator.Hex(dispatched.ProcedurePayload.Span, 64) + ".");
                }
            }

            internal async Task ExpectGarbageAsync(uint service, uint sequence, byte[] payload, string context, CancellationToken cancellationToken)
            {
                RpcSecGssCallDisposition disposition = await ProcessAsync(EncodeCredential(1U, ProcedureData, sequence, service, HardeningDecodeGssMechanism.ContextHandle), payload, cancellationToken).ConfigureAwait(false);
                if (disposition.ContinueProcessing || HardeningDecodeHarness.GetAcceptStatus(disposition.Reply!) != accept_stat.GARBAGE_ARGS)
                {
                    throw new InvalidOperationException(
                        "RPCSEC_GSS " + context + " must get GARBAGE_ARGS (RFC 2203 Section 5.3.3.4), got "
                        + (disposition.ContinueProcessing ? "dispatch" : HardeningDecodeHarness.Describe(disposition.Reply!)) + ".");
                }
            }
        }
    }
}
