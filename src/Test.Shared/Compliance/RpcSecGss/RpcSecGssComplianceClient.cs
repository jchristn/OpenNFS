namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;

    /// <summary>
    /// Builds RPCSEC_GSS calls (RFC 2203) the way a conforming client does, with the compliance mechanism's MIC and
    /// wrap, and checks the replies.
    /// </summary>
    internal static class RpcSecGssComplianceClient
    {
        internal const uint MountProgram = 100005;
        internal const uint MountVersion = 3;
        internal const uint MountExport = 5;
        internal const uint NfsProgram = 100003;
        internal const uint NfsVersion = 3;

        private static int _NextXid = 0x47530000;

        internal static uint NextXid()
        {
            return unchecked((uint)Interlocked.Increment(ref _NextXid));
        }

        internal static RpcMessageEnvelope CreateInitCall(uint xid, uint program, uint version, RpcSecGssProcedure procedure, ReadOnlyMemory<byte> handle, string token, uint gssVersion = RpcSecGssProtocolConstants.Version)
        {
            opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(gssVersion, procedure, 0, RpcSecGssService.None, handle));
            return RpcMessageFactory.CreateCall(xid, program, version, 0, credential, RpcAuthenticationCodec.CreateNone(), RpcSecGssInitArgumentsCodec.Write(new RpcSecGssInitArguments(Encoding.ASCII.GetBytes(token))));
        }

        /// <summary>
        /// Creates a data (or DESTROY) call whose verifier is the MIC of the header through the credential (RFC 2203
        /// Section 5.3.1), with the arguments protected for the service (Sections 5.3.2.2 and 5.3.2.3).
        /// </summary>
        internal static RpcMessageEnvelope CreateDataCall(
            uint xid,
            uint program,
            uint version,
            uint procedure,
            ReadOnlyMemory<byte> handle,
            uint sequenceNumber,
            RpcSecGssService service,
            byte[] arguments,
            RpcSecGssProcedure gssProcedure = RpcSecGssProcedure.Data,
            uint gssVersion = RpcSecGssProtocolConstants.Version,
            uint? bodySequenceNumber = null)
        {
            opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(gssVersion, gssProcedure, sequenceNumber, service, handle));
            byte[] payload = Protect(handle.Span, service, bodySequenceNumber ?? sequenceNumber, arguments);
            RpcMessageEnvelope unsigned = RpcMessageFactory.CreateCall(xid, program, version, procedure, credential, RpcAuthenticationCodec.CreateNone(), payload);
            byte[] encoded = RpcMessageCodec.Encode(unsigned);
            int headerLength = 32 + ((credential.body!.Length + 3) & ~3);
            byte[] checksum = RpcSecGssComplianceMechanism.Mic(handle.Span, encoded.AsSpan(0, headerLength));
            return RpcMessageFactory.CreateCall(xid, program, version, procedure, credential, RpcSecGssVerifierCodec.WriteCallVerifier(checksum), payload);
        }

        internal static byte[] Protect(ReadOnlySpan<byte> handle, RpcSecGssService service, uint sequenceNumber, byte[] arguments)
        {
            if (service != RpcSecGssService.Integrity && service != RpcSecGssService.Privacy)
            {
                return arguments;
            }

            byte[] sequenced = Sequenced(sequenceNumber, arguments);
            return service == RpcSecGssService.Integrity
                ? RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(sequenced, RpcSecGssComplianceMechanism.Mic(handle, sequenced)))
                : RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(RpcSecGssComplianceMechanism.Wrap(handle, sequenced)));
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
        /// Requires an accepted reply whose verifier is RPCSEC_GSS with the MIC of <paramref name="expectedMessage"/>.
        /// </summary>
        internal static void RequireMicVerifier(RpcMessageEnvelope reply, ReadOnlySpan<byte> handle, byte[] expectedMessage, string subject)
        {
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            byte[] expected = RpcSecGssComplianceMechanism.Mic(handle, expectedMessage);
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_ACCEPTED || verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || !verifier.body.AsSpan().SequenceEqual(expected))
            {
                throw new InvalidOperationException(subject + ": the reply verifier is not RPCSEC_GSS with the MIC of " + Convert.ToHexString(expectedMessage) + ".");
            }
        }

        /// <summary>
        /// Reads the SUCCESS results of a protected reply (RFC 2203 Section 5.3.3.2) and checks their sequence number and MIC.
        /// </summary>
        internal static byte[] Unprotect(RpcMessageEnvelope reply, ReadOnlySpan<byte> handle, RpcSecGssService service, uint sequenceNumber, string subject)
        {
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
            if (service != RpcSecGssService.Integrity && service != RpcSecGssService.Privacy)
            {
                return reply.ProcedurePayload.ToArray();
            }

            byte[] sequenced;
            if (service == RpcSecGssService.Integrity)
            {
                RpcSecGssIntegrityData integrity = RpcSecGssIntegrityDataCodec.Read(reply.ProcedurePayload);
                sequenced = integrity.SequencedPayload.ToArray();
                if (!RpcSecGssComplianceMechanism.Mic(handle, sequenced).AsSpan().SequenceEqual(integrity.Checksum.Span))
                {
                    throw new InvalidOperationException(subject + ": the rpc_gss_integ_data checksum is not the MIC of databody_integ.");
                }
            }
            else
            {
                sequenced = RpcSecGssComplianceMechanism.Unwrap(handle, RpcSecGssPrivacyDataCodec.Read(reply.ProcedurePayload).WrappedPayload.Span);
            }

            if (sequenced.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(sequenced) != sequenceNumber)
            {
                throw new InvalidOperationException(subject + ": the protected results do not start with sequence number " + sequenceNumber + ".");
            }

            return sequenced.AsSpan(4).ToArray();
        }

        /// <summary>
        /// Establishes a context in one round with token <c>single</c> and returns its handle.
        /// </summary>
        internal static async Task<byte[]> EstablishAsync(RpcComplianceWire wire, uint program, uint version, CancellationToken cancellationToken)
        {
            RpcSecGssInitResult result = await EstablishContextAsync(wire, program, version, cancellationToken).ConfigureAwait(false);
            return result.ContextHandle.ToArray();
        }

        /// <summary>
        /// Establishes a context in one round with token <c>single</c> and returns the whole rpc_gss_init_res, so a case
        /// can use the seq_window the server advertised (RFC 2203 Section 5.2.3.1; the server chooses it, Section 5.3.3.1).
        /// </summary>
        internal static async Task<RpcSecGssInitResult> EstablishContextAsync(RpcComplianceWire wire, uint program, uint version, CancellationToken cancellationToken)
        {
            uint xid = NextXid();
            RpcMessageEnvelope reply = await wire.CallAsync(CreateInitCall(xid, program, version, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "single"), cancellationToken).ConfigureAwait(false);
            RpcComplianceWire.RequireReplyTo(reply, xid, "INIT");
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, "INIT");
            RpcSecGssInitResult result = RpcSecGssInitResultCodec.Read(reply.ProcedurePayload);
            if (result.MajorStatus != RpcSecGssMajorStatus.Complete || result.ContextHandle.IsEmpty)
            {
                throw new InvalidOperationException("INIT did not complete: gss_major " + result.MajorStatus + ".");
            }

            return result;
        }

        internal static Task SendAsync(RpcComplianceWire wire, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return wire.SendFramedAsync(RecordMarkingCodec.EncodeMessage(RpcMessageCodec.Encode(call), 1 << 20), cancellationToken);
        }
    }
}
