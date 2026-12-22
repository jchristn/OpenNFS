namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using System.Buffers.Binary;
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
            if (credential is null || credential.flavor != auth_flavor.RPCSEC_GSS)
            {
                return RpcSecGssCallDisposition.Continue();
            }

            uint xid = request.Header.xid;
            if (!authenticator.IsMechanismRegistered || mechanism is null)
            {
                return Reject(xid, auth_stat.AUTH_TOOWEAK);
            }

            RpcSecGssCredentialBody body;
            try
            {
                body = RpcSecGssCredentialCodec.Read(credential);
            }
            catch (RpcSecGssCodecException)
            {
                // RFC 2203 Section 5.3.3.3: a bad length, an illegal control procedure or an illegal service is AUTH_BADCRED.
                return Reject(xid, auth_stat.AUTH_BADCRED);
            }

            bool creation = body.Procedure == RpcSecGssProcedure.Init || body.Procedure == RpcSecGssProcedure.ContinueInit;
            if (body.Version != RpcSecGssProtocolConstants.Version)
            {
                // RFC 2203 Sections 5.1 and 5.2.3.2: an unsupported version at creation is AUTH_REJECTEDCRED; Section 5.3.3.3:
                // a version that does not match the context's is AUTH_BADCRED.
                return Reject(xid, creation ? auth_stat.AUTH_REJECTEDCRED : auth_stat.AUTH_BADCRED);
            }

            if (creation)
            {
                bool handleExpected = body.Procedure == RpcSecGssProcedure.ContinueInit;
                if (body.ContextHandle.IsEmpty == handleExpected)
                {
                    return Reject(xid, auth_stat.AUTH_BADCRED);
                }

                return RpcSecGssCallDisposition.WithReply(await BuildInitReplyAsync(request, body, authenticator.ContextStore, mechanism, cancellationToken).ConfigureAwait(false));
            }

            if (body.ContextHandle.IsEmpty)
            {
                return Reject(xid, auth_stat.AUTH_BADCRED);
            }

            // RFC 2203 Section 5.3.3.3: a handle with no context is RPCSEC_GSS_CREDPROBLEM, so the client refreshes it.
            if (!authenticator.ContextStore.TryGet(body.ContextHandle, out RpcSecGssContext? context) || context is null)
            {
                return Reject(xid, auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }

            // RFC 2203 Section 5.3.3.3: a sequence number above MAXSEQ is RPCSEC_GSS_CTXPROBLEM.
            if (body.SequenceNumber > RpcSecGssProtocolConstants.MaximumSequenceNumber)
            {
                return Reject(xid, auth_stat.RPCSEC_GSS_CTXPROBLEM);
            }

            // RFC 2203 Sections 5.3.1 and 5.3.3.4.2: the verifier is a MIC over the header from xid through the credential.
            if (!await VerifyHeaderAsync(request, body, mechanism, cancellationToken).ConfigureAwait(false))
            {
                return Reject(xid, auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }

            // RFC 2203 Section 5.3.3.1: a sequence number below the window or already seen is silently discarded.
            if (!context.SequenceWindow.TryAccept(body.SequenceNumber))
            {
                return RpcSecGssCallDisposition.Discard();
            }

            RpcSecGssAuthenticatedCall authenticatedCall = new RpcSecGssAuthenticatedCall(body, context);
            if (body.Procedure == RpcSecGssProcedure.Destroy)
            {
                // RFC 2203 Section 5.4: the server answers DESTROY as a data request, then destroys the context.
                RpcMessageEnvelope acknowledgement = await CompleteReplyAsync(
                    RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.SUCCESS),
                    authenticatedCall,
                    mechanism,
                    cancellationToken).ConfigureAwait(false);
                authenticator.ContextStore.Remove(body.ContextHandle);
                await mechanism.DeleteSecurityContextAsync(body.ContextHandle, cancellationToken).ConfigureAwait(false);
                return RpcSecGssCallDisposition.WithReply(acknowledgement);
            }

            byte[]? arguments = await UnprotectArgumentsAsync(request.ProcedurePayload, body, mechanism, cancellationToken).ConfigureAwait(false);
            if (arguments is null)
            {
                // RFC 2203 Sections 5.3.3.1, 5.3.3.4.2 and 5.3.3.4.3: a failed argument check, unwrap or sequence match is GARBAGE_ARGS.
                return RpcSecGssCallDisposition.WithReply(await CompleteReplyAsync(
                    RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.GARBAGE_ARGS),
                    authenticatedCall,
                    mechanism,
                    cancellationToken).ConfigureAwait(false));
            }

            RpcMessageEnvelope unprotected = body.Service == RpcSecGssService.Integrity || body.Service == RpcSecGssService.Privacy
                ? new RpcMessageEnvelope(request.Header, arguments, request.RequesterIdentity, request.Connection)
                : request;
            return RpcSecGssCallDisposition.Continue(authenticatedCall, unprotected);
        }

        /// <summary>
        /// Completes the reply to an RPCSEC_GSS data request (RFC 2203 Section 5.3.3.2): the verifier becomes the MIC
        /// of the request's sequence number, and SUCCESS results are protected with the request's service (integrity:
        /// <c>rpc_gss_integ_data</c>; privacy: <c>rpc_gss_priv_data</c>). Replies to calls that did not use
        /// RPCSEC_GSS, denied replies and the no-reply marker are returned unchanged.
        /// </summary>
        /// <param name="reply">The reply the procedure produced.</param>
        /// <param name="authenticatedCall">The authenticated call from <see cref="RpcSecGssCallDisposition.AuthenticatedCall"/>, or <c>null</c>.</param>
        /// <param name="mechanism">The registered mechanism, or <c>null</c>.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>
        /// The completed reply; a MSG_DENIED RPCSEC_GSS_CTXPROBLEM reply when the verifier MIC cannot be computed
        /// (Section 5.3.3.4.1); or <see cref="RpcMessageFactory.NoReply"/> when the results cannot be protected
        /// (Sections 5.3.3.4.1 and 5.3.3.4.4).
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="reply"/> is null.</exception>
        public static async Task<RpcMessageEnvelope> CompleteReplyAsync(
            RpcMessageEnvelope reply,
            RpcSecGssAuthenticatedCall? authenticatedCall,
            IRpcSecGssMechanism? mechanism,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(reply);
            reply_body? replyBody = reply.Header.body?.rbody;
            if (authenticatedCall is null || mechanism is null || RpcMessageFactory.IsNoReply(reply)
                || replyBody?.stat != reply_stat.MSG_ACCEPTED || replyBody.areply is null)
            {
                return reply;
            }

            RpcSecGssCredentialBody credential = authenticatedCall.Credential;
            byte[] sequenceNumber = EncodeUInt32(credential.SequenceNumber);
            byte[] verifierChecksum;
            try
            {
                verifierChecksum = await mechanism.ComputeMicAsync(credential.ContextHandle, sequenceNumber, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Reject(reply.Header.xid, auth_stat.RPCSEC_GSS_CTXPROBLEM).Reply!;
            }

            ReadOnlyMemory<byte> payload = reply.ProcedurePayload;
            if (replyBody.areply.reply_data?.stat == accept_stat.SUCCESS
                && (credential.Service == RpcSecGssService.Integrity || credential.Service == RpcSecGssService.Privacy))
            {
                byte[] sequenced = Concatenate(sequenceNumber, payload.Span);
                try
                {
                    if (credential.Service == RpcSecGssService.Integrity)
                    {
                        byte[] checksum = await mechanism.ComputeMicAsync(credential.ContextHandle, sequenced, cancellationToken).ConfigureAwait(false);
                        payload = RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(sequenced, checksum));
                    }
                    else
                    {
                        byte[] wrapped = await mechanism.WrapAsync(credential.ContextHandle, sequenced, cancellationToken).ConfigureAwait(false);
                        payload = RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(wrapped));
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return RpcMessageFactory.NoReply;
                }
            }

            rpc_msg header = new rpc_msg
            {
                xid = reply.Header.xid,
                body = new rpc_msg_body
                {
                    mtype = msg_type.REPLY,
                    rbody = new reply_body
                    {
                        stat = reply_stat.MSG_ACCEPTED,
                        areply = new accepted_reply
                        {
                            verf = RpcSecGssVerifierCodec.WriteReplyVerifier(verifierChecksum),
                            reply_data = replyBody.areply.reply_data,
                        },
                    },
                },
            };
            return new RpcMessageEnvelope(header, payload, reply.RequesterIdentity, reply.Connection);
        }

        private static RpcSecGssCallDisposition Reject(uint xid, auth_stat status)
        {
            return RpcSecGssCallDisposition.WithReply(RpcMessageFactory.CreateRejectedReply(
                xid: xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: status));
        }

        private static async Task<bool> VerifyHeaderAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            opaque_auth? verifier = request.Header.body?.cbody?.verf;
            if (verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || verifier.body.Length == 0)
            {
                return false;
            }

            // The header from xid through the credential: xid, mtype, rpcvers, prog, vers, proc, the credential flavor
            // and length, and the padded credential body. XDR is canonical, so re-encoding the call gives the wire bytes.
            byte[] encoded = RpcMessageCodec.Encode(request);
            int credentialLength = request.Header.body!.cbody!.cred!.body?.Length ?? 0;
            int headerLength = 32 + ((credentialLength + 3) & ~3);
            if (encoded.Length < headerLength)
            {
                return false;
            }

            try
            {
                return await mechanism.VerifyMicAsync(body.ContextHandle, new ReadOnlyMemory<byte>(encoded, 0, headerLength), verifier.body, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return false;
            }
        }

        private static async Task<byte[]?> UnprotectArgumentsAsync(
            ReadOnlyMemory<byte> payload,
            RpcSecGssCredentialBody body,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            if (body.Service != RpcSecGssService.Integrity && body.Service != RpcSecGssService.Privacy)
            {
                return payload.ToArray();
            }

            byte[] sequenced;
            try
            {
                if (body.Service == RpcSecGssService.Integrity)
                {
                    RpcSecGssIntegrityData integrity = RpcSecGssIntegrityDataCodec.Read(payload);
                    if (!await mechanism.VerifyMicAsync(body.ContextHandle, integrity.SequencedPayload, integrity.Checksum, cancellationToken).ConfigureAwait(false))
                    {
                        return null;
                    }

                    sequenced = integrity.SequencedPayload.ToArray();
                }
                else
                {
                    RpcSecGssPrivacyData privacy = RpcSecGssPrivacyDataCodec.Read(payload);
                    sequenced = await mechanism.UnwrapAsync(body.ContextHandle, privacy.WrappedPayload, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return null;
            }

            if (sequenced.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(sequenced) != body.SequenceNumber)
            {
                return null;
            }

            return sequenced.AsSpan(4).ToArray();
        }

        private static async Task<RpcMessageEnvelope> BuildInitReplyAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            IRpcSecGssContextStore contextStore,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            byte[] inboundToken = ExtractInitToken(request.ProcedurePayload);

            RpcSecGssAcceptResult acceptResult = await OpenNfsServerInstrumentation.TrackBackendValueAsync(
                OpenNfsTelemetryNames.CapabilityGssMechanism,
                "accept_security_context",
                mechanism,
                inboundToken,
                (host, token) => host.AcceptSecurityContextAsync(body.ContextHandle, token, cancellationToken)).ConfigureAwait(false);

            bool complete = acceptResult.MajorStatus == RpcSecGssMajorStatus.Complete;
            bool proceeding = complete || acceptResult.MajorStatus == RpcSecGssMajorStatus.ContinueNeeded;
            uint window = RpcSecGssProtocolConstants.DefaultSequenceWindowSize;
            byte[]? windowChecksum = null;
            if (complete && !acceptResult.ContextHandle.IsEmpty)
            {
                // RFC 2203 Section 5.2.3.1: the verifier of a GSS_S_COMPLETE reply is the MIC of seq_window in network order.
                try
                {
                    windowChecksum = await mechanism.ComputeMicAsync(acceptResult.ContextHandle, EncodeUInt32(window), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A context that cannot compute a MIC cannot answer any data request (Section 5.3.3.2), so creation fails.
                    await mechanism.DeleteSecurityContextAsync(acceptResult.ContextHandle, cancellationToken).ConfigureAwait(false);
                    proceeding = false;
                }
            }

            if (!proceeding || acceptResult.ContextHandle.IsEmpty)
            {
                // RFC 2203 Section 5.2.3.1: when gss_major is neither COMPLETE nor CONTINUE_NEEDED, handle and gss_token are NULL.
                if (!body.ContextHandle.IsEmpty)
                {
                    contextStore.Remove(body.ContextHandle);
                }

                RpcSecGssInitResult failure = new RpcSecGssInitResult(
                    contextHandle: ReadOnlyMemory<byte>.Empty,
                    majorStatus: proceeding ? RpcSecGssMajorStatus.Failure : acceptResult.MajorStatus,
                    minorStatus: acceptResult.MinorStatus,
                    sequenceWindow: window,
                    token: ReadOnlyMemory<byte>.Empty);
                return RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.SUCCESS, procedurePayload: RpcSecGssInitResultCodec.Write(failure));
            }

            opaque_auth? verifier = null;
            if (complete)
            {
                verifier = RpcSecGssVerifierCodec.WriteReplyVerifier(windowChecksum);
                contextStore.Register(new RpcSecGssContext(
                    acceptResult.ContextHandle,
                    mechanism.MechanismName,
                    acceptResult.InitiatorPrincipal ?? string.Empty,
                    new RpcSecGssSequenceWindow(window)));
            }

            RpcSecGssInitResult result = new RpcSecGssInitResult(
                contextHandle: acceptResult.ContextHandle,
                majorStatus: acceptResult.MajorStatus,
                minorStatus: acceptResult.MinorStatus,
                sequenceWindow: window,
                token: acceptResult.OutboundToken);
            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS,
                verifier: verifier,
                procedurePayload: RpcSecGssInitResultCodec.Write(result));
        }

        private static byte[] EncodeUInt32(uint value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] Concatenate(byte[] prefix, ReadOnlySpan<byte> rest)
        {
            byte[] bytes = new byte[prefix.Length + rest.Length];
            prefix.CopyTo(bytes, 0);
            rest.CopyTo(bytes.AsSpan(prefix.Length));
            return bytes;
        }

        private static byte[] ExtractInitToken(ReadOnlyMemory<byte> payload)
        {
            if (payload.IsEmpty)
            {
                return Array.Empty<byte>();
            }

            try
            {
                return RpcSecGssInitArgumentsCodec.Read(payload).Token.ToArray();
            }
            catch (RpcSecGssCodecException)
            {
                return Array.Empty<byte>();
            }
        }
    }
}
