namespace OpenNFS.Client.Internal
{
    using System;
    using System.Buffers;
    using System.Buffers.Binary;
    using System.Net.Security;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Compound;
    using OpenNFS.Client.Internal.TransportPipeline;
    using OpenNFS.Client.Raw;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport;

    internal sealed class OpenNfsRpcSecGssExecutionSupport
    {
        private const int MaximumTokenExchangeRounds = 8;
        private const uint NullProcedure = 0;
        private readonly Func<uint> _getNextXid;
        private readonly IOpenNfsRpcExecutor _rpcExecutor;
        private readonly OpenNfsClientSettings _settings;
        private readonly OpenNfsTransportPipeline _transportPipeline;

        internal OpenNfsRpcSecGssExecutionSupport(
            OpenNfsClientSettings settings,
            IOpenNfsRpcExecutor rpcExecutor,
            OpenNfsTransportPipeline transportPipeline,
            Func<uint> getNextXid)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(rpcExecutor);
            ArgumentNullException.ThrowIfNull(transportPipeline);
            ArgumentNullException.ThrowIfNull(getNextXid);

            _settings = settings;
            _rpcExecutor = rpcExecutor;
            _transportPipeline = transportPipeline;
            _getNextXid = getNextXid;
        }

        internal async Task<ReadOnlyMemory<byte>> ExecutePreparedCompoundAsync(
            OpenNfsCompoundPlan plan,
            string operationName,
            OpenNfsTransportPipelineIdempotency idempotency,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(operationName);

            return await ExecuteRpcSecGssCallAsync(
                operationName,
                new RpcProgramBinding(
                    (uint)NFS4_PROGRAM_Program.Program,
                    (uint)NFS4_PROGRAM_Program.Version_NFS_V4),
                plan.TransportPolicy,
                plan.CandidateEndpoints,
                (uint)NFS4_PROGRAM_Program.Program,
                (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND,
                OpenNfsCompoundPayloadCodec.Encode(plan),
                idempotency,
                cancellationToken).ConfigureAwait(false);
        }

        internal async Task<ReadOnlyMemory<byte>> ExecutePreparedV3ProcedureAsync(
            OpenNfsV3ProcedurePlan plan,
            string operationName,
            OpenNfsTransportPipelineIdempotency idempotency,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(operationName);

            uint programNumber = ConvertToRpcUInt32(plan.ProgramNumber, "program number");
            uint versionNumber = ConvertToRpcUInt32(plan.VersionNumber, "version number");
            return await ExecuteRpcSecGssCallAsync(
                operationName,
                new RpcProgramBinding(programNumber, versionNumber),
                plan.TransportPolicy,
                plan.CandidateEndpoints,
                programNumber,
                versionNumber,
                plan.ProcedureNumber,
                plan.ProcedurePayload,
                idempotency,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<ReadOnlyMemory<byte>> ExecuteRpcSecGssCallAsync(
            string operationName,
            RpcProgramBinding programBinding,
            OpenNfsClientTransportPolicy transportPolicy,
            System.Collections.Generic.IReadOnlyList<OpenNfsEndpoint> candidateEndpoints,
            uint programNumber,
            uint versionNumber,
            uint procedureNumber,
            ReadOnlyMemory<byte> procedurePayload,
            OpenNfsTransportPipelineIdempotency idempotency,
            CancellationToken cancellationToken)
        {
            OpenNfsRpcSecGssOptions options = RequireRpcSecGssOptions();
            EnsureSupportedService(options);
            EnsureIntegrityChecksAvailable(operationName);

            using NegotiateAuthentication clientAuthentication = CreateClientAuthentication(options);
            ReadOnlyMemory<byte> contextHandle = await EstablishContextAsync(
                clientAuthentication,
                operationName,
                programBinding,
                transportPolicy,
                candidateEndpoints,
                programNumber,
                versionNumber,
                procedureNumber,
                cancellationToken).ConfigureAwait(false);

            // RFC 2203 Section 5.3.1: DATA carries the service, the context handle, a sequence number and a verifier
            // holding the MIC of the header through the credential; Section 5.3.3.2: the reply verifier is the MIC of
            // that sequence number. Section 5.4: the context is destroyed when the client is done with it.
            const uint DataSequenceNumber = 1;
            RpcMessageEnvelope replyEnvelope;
            try
            {
                replyEnvelope = await SendCallAsync(
                    operationName,
                    programBinding,
                    transportPolicy,
                    candidateEndpoints,
                    programNumber,
                    versionNumber,
                    procedureNumber,
                    CreateCredential(RpcSecGssProcedure.Data, DataSequenceNumber, contextHandle),
                    null,
                    procedurePayload,
                    idempotency,
                    cancellationToken,
                    clientAuthentication).ConfigureAwait(false);
                VerifyDataReplyVerifier(clientAuthentication, replyEnvelope, DataSequenceNumber, operationName);
            }
            finally
            {
                await DestroyContextAsync(
                    clientAuthentication,
                    operationName,
                    programBinding,
                    transportPolicy,
                    candidateEndpoints,
                    programNumber,
                    versionNumber,
                    contextHandle,
                    DataSequenceNumber + 1,
                    cancellationToken).ConfigureAwait(false);
            }

            return RpcMessageCodec.Encode(replyEnvelope);
        }

        private async Task<ReadOnlyMemory<byte>> EstablishContextAsync(
            NegotiateAuthentication clientAuthentication,
            string operationName,
            RpcProgramBinding programBinding,
            OpenNfsClientTransportPolicy transportPolicy,
            System.Collections.Generic.IReadOnlyList<OpenNfsEndpoint> candidateEndpoints,
            uint programNumber,
            uint versionNumber,
            uint procedureNumber,
            CancellationToken cancellationToken)
        {
            byte[]? inboundToken = null;
            ReadOnlyMemory<byte> contextHandle = ReadOnlyMemory<byte>.Empty;
            bool clientCompleted = false;
            uint? completedWindow = null;
            opaque_auth? completedVerifier = null;

            for (int round = 0; round < MaximumTokenExchangeRounds; round++)
            {
                NegotiateAuthenticationStatusCode clientStatusCode;
                byte[]? outboundToken = clientAuthentication.GetOutgoingBlob(inboundToken, out clientStatusCode);

                if (clientStatusCode == NegotiateAuthenticationStatusCode.Completed)
                {
                    clientCompleted = true;
                }
                else if (clientStatusCode != NegotiateAuthenticationStatusCode.ContinueNeeded)
                {
                    throw CreateAuthenticationException(
                        operationName,
                        "RPCSEC_GSS context establishment failed on the client side with NegotiateAuthentication status '"
                        + clientStatusCode.ToString() + "'.");
                }

                if (outboundToken is null || outboundToken.Length < 1)
                {
                    if (clientCompleted && !contextHandle.IsEmpty && completedWindow.HasValue)
                    {
                        VerifyWindowVerifier(clientAuthentication, completedVerifier, completedWindow.Value, operationName);
                        return contextHandle;
                    }

                    throw CreateAuthenticationException(
                        operationName,
                        "RPCSEC_GSS context establishment produced an empty client token before the context completed.");
                }

                RpcSecGssCredentialBody credentialBody = new RpcSecGssCredentialBody(
                    version: RpcSecGssProtocolConstants.Version,
                    procedure: contextHandle.IsEmpty ? RpcSecGssProcedure.Init : RpcSecGssProcedure.ContinueInit,
                    sequenceNumber: 0,
                    service: RpcSecGssService.None,
                    contextHandle: contextHandle);

                // RFC 2203 Section 5.2.2: creation requests use NULLPROC and the NULL verifier.
                RpcMessageEnvelope replyEnvelope = await SendCallAsync(
                    operationName + " RPCSEC_GSS INIT",
                    programBinding,
                    transportPolicy,
                    candidateEndpoints,
                    programNumber,
                    versionNumber,
                    NullProcedure,
                    RpcSecGssCredentialCodec.Write(credentialBody),
                    RpcAuthenticationCodec.CreateNone(),
                    RpcSecGssInitArgumentsCodec.Write(new RpcSecGssInitArguments(outboundToken)),
                    OpenNfsTransportPipelineIdempotency.NonIdempotent,
                    cancellationToken).ConfigureAwait(false);

                RpcSecGssInitResult initResult = RpcSecGssInitResultCodec.Read(
                    OpenNfsRpcReplyDecoder.ReadAcceptedSuccessProcedurePayload(
                        RpcMessageCodec.Encode(replyEnvelope),
                        operationName + " RPCSEC_GSS INIT"));

                contextHandle = initResult.ContextHandle;
                inboundToken = initResult.Token.IsEmpty ? null : initResult.Token.ToArray();


                if (initResult.MajorStatus == RpcSecGssMajorStatus.Complete)
                {
                    completedWindow = initResult.SequenceWindow;
                    completedVerifier = replyEnvelope.Header.body?.rbody?.areply?.verf;
                    if (!clientCompleted)
                    {
                        continue;
                    }

                    VerifyWindowVerifier(clientAuthentication, completedVerifier, completedWindow.Value, operationName);

                    if (contextHandle.IsEmpty)
                    {
                        throw CreateAuthenticationException(
                            operationName,
                            "RPCSEC_GSS context establishment completed without a server context handle.");
                    }

                    return contextHandle;
                }

                if (initResult.MajorStatus != RpcSecGssMajorStatus.ContinueNeeded)
                {
                    throw CreateAuthenticationException(
                        operationName,
                        "RPCSEC_GSS context establishment failed with server major status '"
                        + initResult.MajorStatus.ToString() + "' and minor status " + initResult.MinorStatus + ".");
                }
            }

            throw CreateAuthenticationException(
                operationName,
                "RPCSEC_GSS context establishment exceeded the supported token exchange round limit of "
                + MaximumTokenExchangeRounds + ".");
        }

        private async Task<RpcMessageEnvelope> SendCallAsync(
            string operationName,
            RpcProgramBinding programBinding,
            OpenNfsClientTransportPolicy transportPolicy,
            System.Collections.Generic.IReadOnlyList<OpenNfsEndpoint> candidateEndpoints,
            uint programNumber,
            uint versionNumber,
            uint procedureNumber,
            opaque_auth credential,
            opaque_auth? verifier,
            ReadOnlyMemory<byte> procedurePayload,
            OpenNfsTransportPipelineIdempotency idempotency,
            CancellationToken cancellationToken,
            NegotiateAuthentication? headerSigner = null)
        {
            uint xid = _getNextXid();
            RpcMessageEnvelope callEnvelope = RpcMessageFactory.CreateCall(
                xid: xid,
                program: programNumber,
                version: versionNumber,
                procedure: procedureNumber,
                credential: credential,
                verifier: verifier ?? RpcAuthenticationCodec.CreateNone(),
                procedurePayload: procedurePayload);
            if (headerSigner is not null)
            {
                // RFC 2203 Section 5.3.1: the verifier is the MIC of the header from xid through the credential.
                byte[] encoded = RpcMessageCodec.Encode(callEnvelope);
                int headerLength = 32 + (((credential.body?.Length ?? 0) + 3) & ~3);
                callEnvelope = RpcMessageFactory.CreateCall(
                    xid: xid,
                    program: programNumber,
                    version: versionNumber,
                    procedure: procedureNumber,
                    credential: credential,
                    verifier: RpcSecGssVerifierCodec.WriteCallVerifier(ComputeMic(headerSigner, encoded.AsSpan(0, headerLength))),
                    procedurePayload: procedurePayload);
            }
            OpenNfsRpcExecutionRequest executionRequest = new OpenNfsRpcExecutionRequest(
                operationName,
                programBinding,
                transportPolicy,
                callEnvelope);
            OpenNfsTransportPipelineRequest pipelineRequest = new OpenNfsTransportPipelineRequest(
                operationName: operationName,
                candidateEndpoints: candidateEndpoints,
                connectionTimeout: _settings.ConnectionTimeout,
                responseTimeout: _settings.ResponseTimeout,
                retryPolicy: _settings.RetryPolicy,
                idempotency: idempotency);

            return await _transportPipeline.ExecuteAsync(
                pipelineRequest,
                (attempt, token) => _rpcExecutor.ExecuteAsync(executionRequest, attempt, token),
                (attempt, replyEnvelope) => OpenNfsRpcReplyDecoder.ValidateReplyEnvelope(replyEnvelope, xid, operationName),
                cancellationToken).ConfigureAwait(false);
        }

        private static opaque_auth CreateCredential(RpcSecGssProcedure procedure, uint sequenceNumber, ReadOnlyMemory<byte> contextHandle)
        {
            return RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(
                version: RpcSecGssProtocolConstants.Version,
                procedure: procedure,
                sequenceNumber: sequenceNumber,
                service: RpcSecGssService.None,
                contextHandle: contextHandle));
        }

        private static void VerifyWindowVerifier(NegotiateAuthentication clientAuthentication, opaque_auth? verifier, uint window, string operationName)
        {
            // RFC 2203 Section 5.2.3.1: a GSS_S_COMPLETE reply carries the MIC of seq_window.
            if (!VerifyMic(clientAuthentication, EncodeUInt32(window), verifier))
            {
                throw CreateAuthenticationException(
                    operationName,
                    "The RPCSEC_GSS context creation reply verifier is not the MIC of seq_window (RFC 2203 Section 5.2.3.1).");
            }
        }

        private static void VerifyDataReplyVerifier(NegotiateAuthentication clientAuthentication, RpcMessageEnvelope reply, uint sequenceNumber, string operationName)
        {
            reply_body? body = reply.Header.body?.rbody;
            if (body?.stat != reply_stat.MSG_ACCEPTED)
            {
                return;
            }

            // RFC 2203 Section 5.3.3.2: an accepted data reply carries the MIC of the request's sequence number.
            if (!VerifyMic(clientAuthentication, EncodeUInt32(sequenceNumber), body.areply?.verf))
            {
                throw CreateAuthenticationException(
                    operationName,
                    "The RPCSEC_GSS reply verifier is not the MIC of the request sequence number (RFC 2203 Section 5.3.3.2).");
            }
        }

        private static bool VerifyMic(NegotiateAuthentication clientAuthentication, byte[] message, opaque_auth? verifier)
        {
            if (verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || verifier.body.Length == 0)
            {
                return false;
            }

#if NET10_0_OR_GREATER
            return clientAuthentication.VerifyIntegrityCheck(message, verifier.body);
#else
            _ = clientAuthentication;
            _ = message;
            return false;
#endif
        }

        private static byte[] ComputeMic(NegotiateAuthentication clientAuthentication, ReadOnlySpan<byte> message)
        {
#if NET10_0_OR_GREATER
            ArrayBufferWriter<byte> writer = new ArrayBufferWriter<byte>();
            clientAuthentication.ComputeIntegrityCheck(message, writer);
            return writer.WrittenSpan.ToArray();
#else
            _ = clientAuthentication;
            _ = message.Length;
            throw new PlatformNotSupportedException("GSS_GetMIC is not exposed by .NET 8 NegotiateAuthentication.");
#endif
        }

        private static byte[] EncodeUInt32(uint value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }

        private static void EnsureIntegrityChecksAvailable(string operationName)
        {
#if NET10_0_OR_GREATER
            _ = operationName;
#else
            // RFC 2203 Sections 5.3.1 and 5.3.3.2: every data request and reply carries a MIC, which .NET 8
            // NegotiateAuthentication cannot compute or verify.
            throw new OpenNfsClientProtocolException(
                "RPCSEC_GSS needs GSS_GetMIC and GSS_VerifyMIC for the call and reply verifiers (RFC 2203 Sections 5.3.1 and 5.3.3.2), which .NET 8 NegotiateAuthentication does not expose. Use the net10.0 build of OpenNFS.Client.",
                contextName: operationName,
                category: OpenNfsErrorCategory.Unsupported,
                isRetryable: false,
                innerException: null);
#endif
        }

        private async Task DestroyContextAsync(
            NegotiateAuthentication clientAuthentication,
            string operationName,
            RpcProgramBinding programBinding,
            OpenNfsClientTransportPolicy transportPolicy,
            System.Collections.Generic.IReadOnlyList<OpenNfsEndpoint> candidateEndpoints,
            uint programNumber,
            uint versionNumber,
            ReadOnlyMemory<byte> contextHandle,
            uint sequenceNumber,
            CancellationToken cancellationToken)
        {
            // RFC 2203 Section 5.4: DESTROY is a NULLPROC data-style request; when it fails the client needs no special action.
            try
            {
                await SendCallAsync(
                    operationName + " RPCSEC_GSS DESTROY",
                    programBinding,
                    transportPolicy,
                    candidateEndpoints,
                    programNumber,
                    versionNumber,
                    NullProcedure,
                    CreateCredential(RpcSecGssProcedure.Destroy, sequenceNumber, contextHandle),
                    null,
                    ReadOnlyMemory<byte>.Empty,
                    OpenNfsTransportPipelineIdempotency.NonIdempotent,
                    cancellationToken,
                    clientAuthentication).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
            }
        }

        private static NegotiateAuthentication CreateClientAuthentication(OpenNfsRpcSecGssOptions options)
        {
            NegotiateAuthenticationClientOptions clientOptions = new NegotiateAuthenticationClientOptions
            {
                Package = "Kerberos",
                TargetName = options.TargetName,
                RequiredProtectionLevel = ProtectionLevel.EncryptAndSign,
            };

            return new NegotiateAuthentication(clientOptions);
        }

        private OpenNfsRpcSecGssOptions RequireRpcSecGssOptions()
        {
            if (_settings.RpcSecGssOptions is null)
            {
                throw new OpenNfsClientProtocolException(
                    "RPCSEC_GSS was selected as the authentication flavor, but no RPCSEC_GSS client options were configured. "
                    + "Use OpenNfsClientBuilder.WithRpcSecGss(...) or WithRpcSecGssKerberos(...).",
                    contextName: nameof(OpenNfsAuthenticationFlavor.RpcSecGss),
                    category: OpenNfsErrorCategory.Unsupported,
                    isRetryable: false,
                    innerException: null);
            }

            return _settings.RpcSecGssOptions;
        }

        private static void EnsureSupportedService(OpenNfsRpcSecGssOptions options)
        {
            if (options.Service != OpenNfsRpcGssService.None)
            {
                throw new OpenNfsClientProtocolException(
                    "The current public RPCSEC_GSS client runtime supports only OpenNfsRpcGssService.None. "
                    + "Integrity and privacy payload protection remain a follow-up because the public server and client "
                    + "surfaces do not yet enforce or unwrap wrapped DATA payloads end to end.",
                    contextName: nameof(OpenNfsRpcSecGssOptions.Service),
                    category: OpenNfsErrorCategory.Unsupported,
                    isRetryable: false,
                    innerException: null);
            }
        }

        private static OpenNfsClientProtocolException CreateAuthenticationException(string operationName, string message)
        {
            return new OpenNfsClientProtocolException(
                message,
                operationName,
                OpenNfsErrorCategory.ProtocolError,
                isRetryable: false,
                innerException: null);
        }

        private static uint ConvertToRpcUInt32(ulong value, string fieldName)
        {
            if (value > uint.MaxValue)
            {
                throw new OpenNfsClientProtocolException(
                    "The planned ONC RPC " + fieldName + " value " + value + " exceeds the 32-bit wire range.");
            }

            return (uint)value;
        }
    }
}
