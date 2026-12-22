namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Centralizes the RPCSEC_GSS credential processing path that every v3-era ONC RPC dispatcher
    /// shares: detect the auth flavor, evaluate the credential through the configured authenticator,
    /// route INIT / CONTINUE_INIT / DESTROY procedures through the registered mechanism, and signal
    /// to the caller whether the request should continue on to normal procedure dispatch.
    /// </summary>
    public static class RpcSecGssCallProcessor
    {
        /// <summary>
        /// Inspects the inbound call's credential, runs it through the authenticator + mechanism, and
        /// returns the disposition. The caller passes back the outcome's reply envelope when one is
        /// produced (rejection, INIT result, DESTROY ack); otherwise the caller continues to its own
        /// procedure dispatch using the returned authenticated identity.
        /// </summary>
        /// <param name="request">The inbound call envelope.</param>
        /// <param name="authenticator">The authenticator. Always non-null on a configured server.</param>
        /// <param name="mechanism">The registered mechanism, or <c>null</c> when none is configured.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>The disposition.</returns>
        public static Task<RpcSecGssCallDisposition> ProcessAsync(
            RpcMessageEnvelope request,
            RpcSecGssAuthenticator authenticator,
            IRpcSecGssMechanism? mechanism,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(authenticator);
            cancellationToken.ThrowIfCancellationRequested();

            if (request.Header.body?.cbody?.cred?.flavor != auth_flavor.RPCSEC_GSS)
            {
                return ProcessCoreAsync(request, authenticator, mechanism, cancellationToken);
            }

            return ProcessObservedAsync(request, authenticator, mechanism, cancellationToken);
        }

        private static async Task<RpcSecGssCallDisposition> ProcessObservedAsync(
            RpcMessageEnvelope request,
            RpcSecGssAuthenticator authenticator,
            IRpcSecGssMechanism? mechanism,
            CancellationToken cancellationToken)
        {
            Activity? activity = OpenNfsServerInstrumentation.StartStageActivity(OpenNfsTelemetryNames.StageAuth);
            try
            {
                RpcSecGssCallDisposition disposition = await ProcessCoreAsync(request, authenticator, mechanism, cancellationToken).ConfigureAwait(false);
                string procedure = disposition.ContinueProcessing ? OpenNfsTelemetryNames.GssProcedureData : OpenNfsTelemetryNames.GssProcedureControl;
                string result = disposition.ContinueProcessing
                    ? OpenNfsTelemetryNames.ResultAccepted
                    : disposition.Reply?.Header.body?.rbody?.stat == reply_stat.MSG_DENIED ? OpenNfsTelemetryNames.ResultRejected : OpenNfsTelemetryNames.ResultCompleted;
                OpenNfsServerInstrumentation.RecordRpcSecGss(procedure, result);
                if (activity is not null)
                {
                    activity.SetTag(OpenNfsTelemetryNames.AttributeGssProcedure, procedure);
                    activity.SetTag(OpenNfsTelemetryNames.AttributeResult, result);
                    activity.SetStatus(result == OpenNfsTelemetryNames.ResultRejected ? ActivityStatusCode.Error : ActivityStatusCode.Ok, result == OpenNfsTelemetryNames.ResultRejected ? "AUTH_ERROR" : null);
                }

                return disposition;
            }
            catch (Exception exception)
            {
                OpenNfsServerInstrumentation.RecordRpcSecGss(OpenNfsTelemetryNames.ValueUnknown, OpenNfsTelemetryNames.ResultError);
                OpenNfsTelemetryErrors.MarkFailed(activity, exception, OpenNfsTelemetryErrors.GetErrorType(exception));
                throw;
            }
            finally
            {
                OpenNfsTelemetryErrors.EndActivity(activity);
            }
        }

        private static async Task<RpcSecGssCallDisposition> ProcessCoreAsync(
            RpcMessageEnvelope request,
            RpcSecGssAuthenticator authenticator,
            IRpcSecGssMechanism? mechanism,
            CancellationToken cancellationToken)
        {

            opaque_auth? credential = request.Header.body?.cbody?.cred;
            if (credential is null)
            {
                return RpcSecGssCallDisposition.Continue();
            }

            if (credential.flavor != auth_flavor.RPCSEC_GSS)
            {
                return RpcSecGssCallDisposition.Continue();
            }

            RpcSecGssAuthenticationResult evaluation = authenticator.Evaluate(credential);
            if (evaluation.Outcome != RpcSecGssAuthenticationOutcome.Accepted)
            {
                RpcMessageEnvelope rejection = RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.AUTH_ERROR,
                    authenticationStatus: evaluation.RejectionStatus ?? auth_stat.AUTH_BADCRED);
                return RpcSecGssCallDisposition.WithReply(rejection);
            }

            RpcSecGssCredentialBody body = evaluation.Credential!;
            switch (body.Procedure)
            {
                case RpcSecGssProcedure.Init:
                case RpcSecGssProcedure.ContinueInit:
                    if (mechanism is null)
                    {
                        return RpcSecGssCallDisposition.WithReply(RpcMessageFactory.CreateRejectedReply(
                            xid: request.Header.xid,
                            status: reject_stat.AUTH_ERROR,
                            authenticationStatus: auth_stat.AUTH_TOOWEAK));
                    }

                    byte[]? inboundToken = ReadInitToken(request.ProcedurePayload);
                    if (inboundToken is null)
                    {
                        // RFC 2203 Section 5.2.2: the INIT and CONTINUE_INIT arguments are rpc_gss_init_arg (one opaque
                        // token); anything else is GARBAGE_ARGS (RFC 5531 Section 9).
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    return RpcSecGssCallDisposition.WithReply(await BuildInitReplyAsync(
                        request,
                        body,
                        inboundToken,
                        mechanism,
                        cancellationToken).ConfigureAwait(false));

                case RpcSecGssProcedure.Destroy:
                    if (mechanism is not null)
                    {
                        await mechanism.DeleteSecurityContextAsync(body.ContextHandle, cancellationToken).ConfigureAwait(false);
                    }

                    // RFC 2203 §5.3.3.4: server returns a successful empty reply for DESTROY.
                    return RpcSecGssCallDisposition.WithReply(RpcMessageFactory.CreateAcceptedReply(
                        xid: request.Header.xid,
                        status: accept_stat.SUCCESS));

                case RpcSecGssProcedure.Data:
                    // The sequence-window replay protection has already been applied by the authenticator's Evaluate.
                    // Per-call header verifier validation (RFC 2203 Section 5.3.3.2) is not performed here yet.
                    return await UnwrapDataAsync(request, body, evaluation.Context, mechanism, cancellationToken).ConfigureAwait(false);

                default:
                    return RpcSecGssCallDisposition.WithReply(RpcMessageFactory.CreateRejectedReply(
                        xid: request.Header.xid,
                        status: reject_stat.AUTH_ERROR,
                        authenticationStatus: auth_stat.AUTH_BADCRED));
            }
        }

        private static async Task<RpcSecGssCallDisposition> UnwrapDataAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            RpcSecGssContext? context,
            IRpcSecGssMechanism? mechanism,
            CancellationToken cancellationToken)
        {
            RpcSecGssAuthenticatedCall authenticatedCall = new RpcSecGssAuthenticatedCall(body, context);
            byte[] sequenced;
            switch (body.Service)
            {
                case RpcSecGssService.Integrity:
                    // RFC 2203 Section 5.3.2.2: rpc_gss_integ_data carries the sequence number and arguments, then a MIC
                    // over them. A body that does not decode, a MIC that does not verify, or a sequence number that differs
                    // from the credential's is GARBAGE_ARGS (Section 5.3.3.4).
                    RpcSecGssIntegrityData integrity;
                    try
                    {
                        integrity = RpcSecGssIntegrityDataCodec.Read(request.ProcedurePayload);
                    }
                    catch (RpcSecGssCodecException)
                    {
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    if (mechanism is null
                        || !await TryVerifyMicAsync(mechanism, body.ContextHandle, integrity, cancellationToken).ConfigureAwait(false))
                    {
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    sequenced = integrity.SequencedPayload.ToArray();
                    break;

                case RpcSecGssService.Privacy:
                    // RFC 2203 Section 5.3.2.3: rpc_gss_priv_data is one opaque that GSS_Unwrap turns into the sequence
                    // number and arguments; a body that does not decode or does not unwrap is GARBAGE_ARGS.
                    RpcSecGssPrivacyData privacy;
                    try
                    {
                        privacy = RpcSecGssPrivacyDataCodec.Read(request.ProcedurePayload);
                    }
                    catch (RpcSecGssCodecException)
                    {
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    if (mechanism is null)
                    {
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    try
                    {
                        sequenced = await mechanism.UnwrapAsync(body.ContextHandle, privacy.WrappedPayload, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        // The mechanism's unwrap failure, whatever its type, is a GSS_Unwrap failure (RFC 2203 Section 5.3.3.4).
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    break;

                default:
                    return RpcSecGssCallDisposition.Continue(authenticatedCall);
            }

            if (sequenced is null || sequenced.Length < 4)
            {
                return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
            }

            uint sequenceNumber = new XdrReader(sequenced).ReadUInt32();
            if (sequenceNumber != body.SequenceNumber)
            {
                return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
            }

            return RpcSecGssCallDisposition.Continue(authenticatedCall, new ReadOnlyMemory<byte>(sequenced, 4, sequenced.Length - 4));
        }

        private static async Task<bool> TryVerifyMicAsync(
            IRpcSecGssMechanism mechanism,
            ReadOnlyMemory<byte> contextHandle,
            RpcSecGssIntegrityData integrity,
            CancellationToken cancellationToken)
        {
            try
            {
                return await mechanism.VerifyMicAsync(contextHandle, integrity.SequencedPayload, integrity.Checksum, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // A mechanism that cannot verify the MIC, whatever the exception type, is a GSS_VerifyMIC failure
                // (RFC 2203 Section 5.3.3.4).
                return false;
            }
        }

        private static RpcMessageEnvelope CreateGarbageArgumentsReply(RpcMessageEnvelope request)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.GARBAGE_ARGS);
        }

        private static async Task<RpcMessageEnvelope> BuildInitReplyAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            byte[] inboundToken,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            opaque_auth? verifier = request.Header.body?.cbody?.verf;

            RpcSecGssAcceptResult acceptResult = await OpenNfsServerInstrumentation.TrackBackendValueAsync(
                OpenNfsTelemetryNames.CapabilityGssMechanism,
                "accept_security_context",
                mechanism,
                inboundToken,
                (host, token) => host.AcceptSecurityContextAsync(body.ContextHandle, token, cancellationToken)).ConfigureAwait(false);

            RpcSecGssInitResult result = new RpcSecGssInitResult(
                contextHandle: acceptResult.ContextHandle,
                majorStatus: acceptResult.MajorStatus,
                minorStatus: acceptResult.MinorStatus,
                sequenceWindow: RpcSecGssProtocolConstants.DefaultSequenceWindowSize,
                token: acceptResult.OutboundToken);

            byte[] resultBytes = RpcSecGssInitResultCodec.Write(result);
            _ = verifier;
            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS,
                procedurePayload: resultBytes);
        }

        private static byte[]? ReadInitToken(ReadOnlyMemory<byte> payload)
        {
            try
            {
                return RpcSecGssInitArgumentsCodec.Read(payload).Token.ToArray();
            }
            catch (RpcSecGssCodecException)
            {
                return null;
            }
        }
    }
}
