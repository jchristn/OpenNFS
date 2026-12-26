namespace Test.Shared.Kerberos
{
    using System;
    using System.Buffers.Binary;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using Test.Shared.Compliance;

    /// <summary>
    /// Builds RPCSEC_GSS calls (RFC 2203) with real Kerberos V5 tokens from a <see cref="KerberosTestContext"/> and checks
    /// the replies, the way the Linux kernel client does after rpc.gssd hands it the context.
    /// </summary>
    internal static class KerberosRpcTestClient
    {
        internal const uint MountProgram = 100005;
        internal const uint MountVersion = 3;
        internal const uint MountProcedureMnt = 1;
        internal const uint MountProcedureExport = 5;
        internal const uint NfsProgram = 100003;
        internal const uint NfsVersion = 3;

        private static int _NextXid = 0x4B520000;

        internal static uint NextXid()
        {
            return unchecked((uint)Interlocked.Increment(ref _NextXid));
        }

        internal static RpcMessageEnvelope CreateInitCall(uint xid, uint program, uint version, byte[] token)
        {
            opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(RpcSecGssProtocolConstants.Version, RpcSecGssProcedure.Init, 0, RpcSecGssService.None, ReadOnlyMemory<byte>.Empty));
            return RpcMessageFactory.CreateCall(xid, program, version, 0, credential, RpcAuthenticationCodec.CreateNone(), RpcSecGssInitArgumentsCodec.Write(new RpcSecGssInitArguments(token)));
        }

        /// <summary>
        /// Sends INIT with the context's token and returns the reply and its decoded rpc_gss_init_res.
        /// </summary>
        internal static async Task<RpcSecGssInitResult> InitAsync(RpcComplianceWire wire, uint program, uint version, byte[] token, CancellationToken cancellationToken, Action<RpcMessageEnvelope>? inspect = null)
        {
            uint xid = NextXid();
            RpcMessageEnvelope reply = await wire.CallAsync(CreateInitCall(xid, program, version, token), cancellationToken).ConfigureAwait(false);
            RpcComplianceWire.RequireReplyTo(reply, xid, "INIT");
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "INIT");
            inspect?.Invoke(reply);
            return RpcSecGssInitResultCodec.Read(reply.ProcedurePayload);
        }

        /// <summary>
        /// Establishes a context: INIT must complete with an AP-REP, and the reply verifier must be the acceptor's MIC of
        /// seq_window whose SND_SEQ is the sequence number the AP-REP announced (RFC 2203 Section 5.2.3.1, RFC 4121
        /// Section 4.2.6.1).
        /// </summary>
        internal static async Task<RpcSecGssInitResult> EstablishAsync(RpcComplianceWire wire, uint program, uint version, KerberosTestContext context, CancellationToken cancellationToken)
        {
            opaque_auth? verifier = null;
            RpcSecGssInitResult result = await InitAsync(wire, program, version, context.Token, cancellationToken, reply => verifier = reply.Header.body?.rbody?.areply?.verf).ConfigureAwait(false);
            if (result.MajorStatus != RpcSecGssMajorStatus.Complete || result.ContextHandle.IsEmpty)
            {
                throw new InvalidOperationException("INIT did not complete: gss_major 0x" + ((uint)result.MajorStatus).ToString("X8") + ", gss_minor 0x" + result.MinorStatus.ToString("X8") + ".");
            }

            context.CompleteMutual(result.Token.Span);
            byte[] window = EncodeUInt32(result.SequenceWindow);
            if (verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || !context.VerifyAcceptorMic(window, verifier.body))
            {
                throw new InvalidOperationException("The INIT reply verifier is not the acceptor's RFC 4121 MIC of seq_window.");
            }

            ulong sequence = BinaryPrimitives.ReadUInt64BigEndian(verifier.body.AsSpan(8, 8));
            if (sequence != context.AcceptorSequence)
            {
                throw new InvalidOperationException("The seq_window MIC carries SND_SEQ " + sequence + ", not the " + context.AcceptorSequence + " the AP-REP announced; MIT krb5 would report a sequence gap.");
            }

            return result;
        }

        /// <summary>
        /// Creates a data (or DESTROY) call whose verifier is the initiator MIC of the header (RFC 2203 Section 5.3.1), with
        /// the arguments protected for the service (Sections 5.3.2.2 and 5.3.2.3).
        /// </summary>
        internal static RpcMessageEnvelope CreateDataCall(
            KerberosTestContext context,
            uint xid,
            uint program,
            uint version,
            uint procedure,
            ReadOnlyMemory<byte> handle,
            uint sequenceNumber,
            RpcSecGssService service,
            byte[] arguments,
            RpcSecGssProcedure gssProcedure = RpcSecGssProcedure.Data,
            Func<byte[], byte[]>? headerMicOverride = null)
        {
            opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(RpcSecGssProtocolConstants.Version, gssProcedure, sequenceNumber, service, handle));
            byte[] payload = Protect(context, service, sequenceNumber, arguments);
            RpcMessageEnvelope unsigned = RpcMessageFactory.CreateCall(xid, program, version, procedure, credential, RpcAuthenticationCodec.CreateNone(), payload);
            byte[] checksumInput = RpcSecGssVerifierCodec.WriteCallHeaderChecksumInput(unsigned.Header);
            byte[] checksum = headerMicOverride is null ? context.GetMic(checksumInput) : headerMicOverride(checksumInput);
            return RpcMessageFactory.CreateCall(xid, program, version, procedure, credential, RpcSecGssVerifierCodec.WriteCallVerifier(checksum), payload);
        }

        internal static byte[] Protect(KerberosTestContext context, RpcSecGssService service, uint sequenceNumber, byte[] arguments)
        {
            if (service != RpcSecGssService.Integrity && service != RpcSecGssService.Privacy)
            {
                return arguments;
            }

            byte[] sequenced = Sequenced(sequenceNumber, arguments);
            return service == RpcSecGssService.Integrity
                ? RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(sequenced, context.GetMic(sequenced)))
                : RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(context.Wrap(sequenced)));
        }

        /// <summary>
        /// Checks the reply verifier (the acceptor MIC of seq_num, RFC 2203 Section 5.3.3.2) and returns the SUCCESS
        /// results, unprotected for the service.
        /// </summary>
        internal static byte[] Unprotect(KerberosTestContext context, RpcMessageEnvelope reply, RpcSecGssService service, uint sequenceNumber, string subject)
        {
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            if (verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || !context.VerifyAcceptorMic(EncodeUInt32(sequenceNumber), verifier.body))
            {
                throw new InvalidOperationException(subject + ": the reply verifier is not the acceptor's MIC of seq_num " + sequenceNumber + ".");
            }

            if (service != RpcSecGssService.Integrity && service != RpcSecGssService.Privacy)
            {
                return reply.ProcedurePayload.ToArray();
            }

            byte[] sequenced;
            if (service == RpcSecGssService.Integrity)
            {
                RpcSecGssIntegrityData integrity = RpcSecGssIntegrityDataCodec.Read(reply.ProcedurePayload);
                sequenced = integrity.SequencedPayload.ToArray();
                if (!context.VerifyAcceptorMic(sequenced, integrity.Checksum.Span))
                {
                    throw new InvalidOperationException(subject + ": the rpc_gss_integ_data checksum is not the acceptor's MIC of databody_integ.");
                }
            }
            else
            {
                sequenced = context.UnwrapAcceptor(RpcSecGssPrivacyDataCodec.Read(reply.ProcedurePayload).WrappedPayload.Span);
            }

            if (sequenced.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(sequenced) != sequenceNumber)
            {
                throw new InvalidOperationException(subject + ": the protected results do not start with seq_num " + sequenceNumber + ".");
            }

            return sequenced.AsSpan(4).ToArray();
        }

        internal static byte[] Sequenced(uint sequenceNumber, byte[] body)
        {
            byte[] bytes = new byte[4 + body.Length];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, sequenceNumber);
            body.CopyTo(bytes, 4);
            return bytes;
        }

        internal static byte[] EncodeUInt32(uint value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }

        /// <summary>
        /// The XDR of a MOUNT dirpath argument.
        /// </summary>
        internal static byte[] EncodeDirPath(string path)
        {
            byte[] text = System.Text.Encoding.ASCII.GetBytes(path);
            byte[] bytes = new byte[4 + ((text.Length + 3) & ~3)];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)text.Length);
            text.CopyTo(bytes, 4);
            return bytes;
        }

        internal static Task SendAsync(RpcComplianceWire wire, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return wire.SendFramedAsync(RecordMarkingCodec.EncodeMessage(RpcMessageCodec.Encode(call), 1 << 20), cancellationToken);
        }

        /// <summary>
        /// Sends a call and requires that it gets no reply: an AUTH_NONE NULL sent right behind it must be answered first
        /// (RFC 2203 Section 5.3.3.1 silent discard).
        /// </summary>
        internal static async Task RequireDiscardedAsync(RpcComplianceWire wire, RpcMessageEnvelope call, uint program, uint version, string subject, CancellationToken cancellationToken)
        {
            await SendAsync(wire, call, cancellationToken).ConfigureAwait(false);
            uint probeXid = NextXid();
            await SendAsync(wire, TransportSuiteSupport.CreateNullCall(probeXid, program, version), cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await wire.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            if (reply.Header.xid != probeXid)
            {
                throw new InvalidOperationException(subject + " was answered (xid " + reply.Header.xid + ") instead of discarded.");
            }

            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "the NULL behind " + subject);
        }
    }
}
