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
    /// The server side of RPCSEC_GSS version 1 (RFC 2203): context creation (INIT and CONTINUE_INIT), the data exchange
    /// checks (header checksum, sequence window, integrity and privacy bodies), protection of the reply
    /// (<see cref="SealReplyAsync"/>), and context destruction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="ProcessAsync"/> runs before procedure dispatch. It answers control procedures itself, rejects a bad
    /// credential, silently discards a replayed or out-of-window request (<see cref="RpcSecGssCallDisposition.IsDiscarded"/>,
    /// RFC 2203 Section 5.3.3.1), and hands an authenticated DATA call (with its unwrapped arguments) to the dispatcher.
    /// The dispatcher's reply must then go through <see cref="SealReplyAsync"/>, which adds the reply verifier and wraps
    /// the results for the integrity and privacy services (RFC 2203 Section 5.3.3.2).
    /// </para>
    /// <para>
    /// RPCSEC_GSS version 2 (RFC 5403, channel bindings) is not implemented: a version 2 credential is refused as RFC 2203
    /// Section 5.2.3.2 and Section 5.3.3.3 require for an unsupported version. All members are thread safe.
    /// </para>
    /// </remarks>
    public static class RpcSecGssCallProcessor
    {
        private const uint NullProcedure = 0U;

        /// <summary>
        /// Inspects the inbound call's credential, runs it through the authenticator and mechanism, and returns the
        /// disposition: continue to procedure dispatch (with the authenticated call and, for integrity and privacy, the
        /// unwrapped arguments), send the returned reply, or send nothing.
        /// </summary>
        /// <param name="request">The inbound call envelope.</param>
        /// <param name="authenticator">The authenticator. Always non-null on a configured server.</param>
        /// <param name="mechanism">The registered mechanism, or <c>null</c> when none is configured.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>The disposition.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="authenticator"/> is <c>null</c>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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
                return Task.FromResult(RpcSecGssCallDisposition.Continue());
            }

            return ProcessObservedAsync(request, authenticator, mechanism, cancellationToken);
        }

        /// <summary>
        /// Protects the dispatcher's reply to an authenticated DATA call (RFC 2203 Section 5.3.3.2): an accepted reply gets
        /// the RPCSEC_GSS verifier carrying the checksum of the request's sequence number, and a SUCCESS reply's results are
        /// wrapped as <c>rpc_gss_integ_data</c> (integrity) or <c>rpc_gss_priv_data</c> (privacy) with that sequence number.
        /// A denied reply is returned unchanged.
        /// </summary>
        /// <param name="authenticatedCall">The authenticated call the disposition carried.</param>
        /// <param name="reply">The dispatcher's reply.</param>
        /// <param name="mechanism">The registered mechanism.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>
        /// The reply to send, an <c>AUTH_ERROR</c> / <c>RPCSEC_GSS_CTXPROBLEM</c> rejection when the verifier checksum cannot
        /// be computed (RFC 2203 Section 5.3.3.4.1), or <c>null</c> when nothing must be sent because the results could not
        /// be checksummed or wrapped (RFC 2203 Section 5.3.3.4.1 and Section 5.3.3.4.4).
        /// </returns>
        /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        public static async Task<RpcMessageEnvelope?> SealReplyAsync(
            RpcSecGssAuthenticatedCall authenticatedCall,
            RpcMessageEnvelope reply,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(authenticatedCall);
            ArgumentNullException.ThrowIfNull(reply);
            ArgumentNullException.ThrowIfNull(mechanism);
            cancellationToken.ThrowIfCancellationRequested();

            reply_body? replyBody = reply.Header.body?.rbody;
            accepted_reply? accepted = replyBody?.stat == reply_stat.MSG_ACCEPTED ? replyBody.areply : null;
            if (accepted?.reply_data is null)
            {
                // RFC 2203 Section 5.3.3.3: an MSG_DENIED reply is formulated as usual.
                return reply;
            }

            RpcSecGssCredentialBody credential = authenticatedCall.Credential;
            ReadOnlyMemory<byte> handle = credential.ContextHandle;
            byte[] sequenceNumber = RpcSecGssVerifierCodec.WriteUnsignedInteger(credential.SequenceNumber);
            byte[]? verifierChecksum = await TryComputeMicAsync(mechanism, handle, sequenceNumber, cancellationToken).ConfigureAwait(false);
            if (verifierChecksum is null || verifierChecksum.Length > RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength)
            {
                return CreateRejection(reply.Header.xid, auth_stat.RPCSEC_GSS_CTXPROBLEM);
            }

            ReadOnlyMemory<byte> payload = reply.ProcedurePayload;
            if (accepted.reply_data.stat == accept_stat.SUCCESS && credential.Service != RpcSecGssService.None)
            {
                byte[] dataBody = new byte[4 + payload.Length];
                sequenceNumber.CopyTo(dataBody, 0);
                payload.Span.CopyTo(dataBody.AsSpan(4));
                if (credential.Service == RpcSecGssService.Integrity)
                {
                    byte[]? bodyChecksum = await TryComputeMicAsync(mechanism, handle, dataBody, cancellationToken).ConfigureAwait(false);
                    if (bodyChecksum is null)
                    {
                        return null;
                    }

                    payload = RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(dataBody, bodyChecksum));
                }
                else
                {
                    byte[]? wrapped = await TryWrapAsync(mechanism, handle, dataBody, cancellationToken).ConfigureAwait(false);
                    if (wrapped is null)
                    {
                        return null;
                    }

                    payload = RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(wrapped));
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
                            reply_data = accepted.reply_data,
                        },
                    },
                },
            };

            return new RpcMessageEnvelope(header, payload, reply.RequesterIdentity, reply.Connection);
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
                    : disposition.IsDiscarded || disposition.Reply?.Header.body?.rbody?.stat == reply_stat.MSG_DENIED ? OpenNfsTelemetryNames.ResultRejected : OpenNfsTelemetryNames.ResultCompleted;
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
            call_body? call = request.Header.body?.cbody;
            opaque_auth? credential = call?.cred;
            if (call is null || credential?.flavor != auth_flavor.RPCSEC_GSS)
            {
                return RpcSecGssCallDisposition.Continue();
            }

            RpcSecGssAuthenticationResult evaluation = authenticator.Evaluate(credential);
            if (evaluation.Outcome != RpcSecGssAuthenticationOutcome.Accepted)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, evaluation.RejectionStatus ?? auth_stat.AUTH_BADCRED));
            }

            if (mechanism is null)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.AUTH_TOOWEAK));
            }

            RpcSecGssCredentialBody body = evaluation.Credential!;
            switch (body.Procedure)
            {
                case RpcSecGssProcedure.Init:
                case RpcSecGssProcedure.ContinueInit:
                    // RFC 2203 Section 5.2.2: creation requests go to NULLPROC with the NULL verifier; anything else is an
                    // illegal control request, AUTH_BADCRED (Section 5.3.3.3).
                    if (call.proc != NullProcedure || !IsNullVerifier(call.verf))
                    {
                        return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.AUTH_BADCRED));
                    }

                    byte[]? inboundToken = ReadInitToken(request.ProcedurePayload);
                    if (inboundToken is null)
                    {
                        // RFC 2203 Section 5.2.2: the INIT and CONTINUE_INIT arguments are rpc_gss_init_arg (one opaque
                        // token); anything else is GARBAGE_ARGS (RFC 5531 Section 9) with the NULL verifier (Section 5.2.3.2).
                        return RpcSecGssCallDisposition.WithReply(CreateGarbageArgumentsReply(request));
                    }

                    return RpcSecGssCallDisposition.WithReply(await BuildInitReplyAsync(
                        request,
                        body,
                        inboundToken,
                        authenticator,
                        mechanism,
                        cancellationToken).ConfigureAwait(false));

                case RpcSecGssProcedure.Destroy:
                    return await DestroyAsync(request, call, body, evaluation.Context!, authenticator, mechanism, cancellationToken).ConfigureAwait(false);

                case RpcSecGssProcedure.Data:
                    RpcSecGssCallDisposition? headerFailure = await VerifyHeaderAsync(request, body, evaluation.Context!, mechanism, cancellationToken).ConfigureAwait(false);
                    if (headerFailure is not null)
                    {
                        return headerFailure;
                    }

                    return await UnwrapDataAsync(request, body, evaluation.Context!, mechanism, cancellationToken).ConfigureAwait(false);

                default:
                    return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.AUTH_BADCRED));
            }
        }

        private static async Task<RpcSecGssCallDisposition?> VerifyHeaderAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            RpcSecGssContext context,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            // RFC 2203 Section 7.2.2: a sequence number below the window or already seen is discarded without spending a
            // checksum verification on it.
            if (!context.SequenceWindow.IsAcceptable(body.SequenceNumber))
            {
                return RpcSecGssCallDisposition.Discard();
            }

            // RFC 2203 Section 5.3.1: the verifier is the checksum of the header up to and including the credential;
            // Section 5.3.3.3 and Section 5.3.3.4.2: one that does not verify is RPCSEC_GSS_CREDPROBLEM.
            opaque_auth? verifier = request.Header.body?.cbody?.verf;
            if (verifier?.flavor != auth_flavor.RPCSEC_GSS || verifier.body is null || verifier.body.Length == 0)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.RPCSEC_GSS_CREDPROBLEM));
            }

            byte[] checksumInput = RpcSecGssVerifierCodec.WriteCallHeaderChecksumInput(request.Header);
            bool verified;
            try
            {
                verified = await mechanism.VerifyMicAsync(body.ContextHandle, checksumInput, verifier.body, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                verified = false;
            }

            if (!verified)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.RPCSEC_GSS_CREDPROBLEM));
            }

            // RFC 2203 Section 5.3.3.1: the window moves only after the header checksum verified; a duplicate that raced
            // this one, or a number that fell below the window meanwhile, is discarded.
            if (!context.SequenceWindow.TryAccept(body.SequenceNumber))
            {
                return RpcSecGssCallDisposition.Discard();
            }

            return null;
        }

        private static async Task<RpcSecGssCallDisposition> DestroyAsync(
            RpcMessageEnvelope request,
            call_body call,
            RpcSecGssCredentialBody body,
            RpcSecGssContext context,
            RpcSecGssAuthenticator authenticator,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            // RFC 2203 Section 5.4: DESTROY goes to NULLPROC; its sequence number and header checksum must be valid.
            if (call.proc != NullProcedure)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.AUTH_BADCRED));
            }

            RpcSecGssCallDisposition? headerFailure = await VerifyHeaderAsync(request, body, context, mechanism, cancellationToken).ConfigureAwait(false);
            if (headerFailure is not null)
            {
                return headerFailure;
            }

            // "The server sends a response as it would to a data request": the verifier is the checksum of the sequence
            // number, computed before the context goes away. Like the Linux server, the void result is not wrapped.
            byte[]? checksum = await TryComputeMicAsync(
                mechanism,
                body.ContextHandle,
                RpcSecGssVerifierCodec.WriteUnsignedInteger(body.SequenceNumber),
                cancellationToken).ConfigureAwait(false);

            authenticator.ContextStore.Remove(body.ContextHandle);
            await TryDeleteContextAsync(mechanism, body.ContextHandle).ConfigureAwait(false);
            if (checksum is null || checksum.Length > RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength)
            {
                return RpcSecGssCallDisposition.WithReply(CreateRejection(request.Header.xid, auth_stat.RPCSEC_GSS_CTXPROBLEM));
            }

            return RpcSecGssCallDisposition.WithReply(RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS,
                verifier: RpcSecGssVerifierCodec.WriteReplyVerifier(checksum)));
        }

        private static async Task<RpcSecGssCallDisposition> UnwrapDataAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            RpcSecGssContext context,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            RpcSecGssAuthenticatedCall authenticatedCall = new RpcSecGssAuthenticatedCall(body, context);
            byte[] sequenced;
            switch (body.Service)
            {
                case RpcSecGssService.Integrity:
                    // RFC 2203 Section 5.3.2.2: rpc_gss_integ_data carries the sequence number and arguments, then a MIC
                    // over them. A body that does not decode or a MIC that does not verify is GARBAGE_ARGS (Section
                    // 5.3.3.4.2), and an accepted reply in the data exchange carries the GSS verifier (Section 5.3.3.2).
                    RpcSecGssIntegrityData integrity;
                    try
                    {
                        integrity = RpcSecGssIntegrityDataCodec.Read(request.ProcedurePayload);
                    }
                    catch (RpcSecGssCodecException)
                    {
                        return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
                    }

                    if (!await TryVerifyMicAsync(mechanism, body.ContextHandle, integrity, cancellationToken).ConfigureAwait(false))
                    {
                        return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
                    }

                    sequenced = integrity.SequencedPayload.ToArray();
                    break;

                case RpcSecGssService.Privacy:
                    // RFC 2203 Section 5.3.2.3: rpc_gss_priv_data is one opaque that GSS_Unwrap turns into the sequence
                    // number and arguments; a body that does not decode or does not unwrap is GARBAGE_ARGS (Section 5.3.3.4.3).
                    RpcSecGssPrivacyData privacy;
                    try
                    {
                        privacy = RpcSecGssPrivacyDataCodec.Read(request.ProcedurePayload);
                    }
                    catch (RpcSecGssCodecException)
                    {
                        return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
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
                        // The mechanism's unwrap failure, whatever its type, is a GSS_Unwrap failure.
                        return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                default:
                    // RFC 2203 Section 5.3.2.1: rpc_gss_svc_none arguments are sent as they would be with AUTH_NONE.
                    return RpcSecGssCallDisposition.Continue(authenticatedCall);
            }

            if (sequenced is null || sequenced.Length < 4)
            {
                return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
            }

            // RFC 2203 Section 5.3.3.1: a body sequence number that differs from the credential's is GARBAGE_ARGS.
            uint sequenceNumber = new XdrReader(sequenced).ReadUInt32();
            if (sequenceNumber != body.SequenceNumber)
            {
                return await CreateSealedGarbageArgumentsAsync(request, authenticatedCall, mechanism, cancellationToken).ConfigureAwait(false);
            }

            return RpcSecGssCallDisposition.Continue(authenticatedCall, new ReadOnlyMemory<byte>(sequenced, 4, sequenced.Length - 4));
        }

        private static async Task<RpcSecGssCallDisposition> CreateSealedGarbageArgumentsAsync(
            RpcMessageEnvelope request,
            RpcSecGssAuthenticatedCall authenticatedCall,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            RpcMessageEnvelope? sealedReply = await SealReplyAsync(authenticatedCall, CreateGarbageArgumentsReply(request), mechanism, cancellationToken).ConfigureAwait(false);
            return sealedReply is null ? RpcSecGssCallDisposition.Discard() : RpcSecGssCallDisposition.WithReply(sealedReply);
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
                // A mechanism that cannot verify the MIC, whatever the exception type, is a GSS_VerifyMIC failure.
                return false;
            }
        }

        private static async Task<byte[]?> TryComputeMicAsync(
            IRpcSecGssMechanism mechanism,
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> message,
            CancellationToken cancellationToken)
        {
            try
            {
                return await mechanism.ComputeMicAsync(contextHandle, message, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // A mechanism that cannot compute the MIC, whatever the exception type, is a GSS_GetMIC failure.
                return null;
            }
        }

        private static async Task<byte[]?> TryWrapAsync(
            IRpcSecGssMechanism mechanism,
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> plaintext,
            CancellationToken cancellationToken)
        {
            try
            {
                return await mechanism.WrapAsync(contextHandle, plaintext, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // A mechanism that cannot wrap, whatever the exception type, is a GSS_Wrap failure.
                return null;
            }
        }

        private static async Task TryDeleteContextAsync(IRpcSecGssMechanism mechanism, ReadOnlyMemory<byte> contextHandle)
        {
            try
            {
                // Releasing the mechanism's state must not be abandoned half way by a canceled request.
                await mechanism.DeleteSecurityContextAsync(contextHandle, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A context the mechanism no longer knows, or fails to release, is gone from the store either way.
            }
        }

        private static bool IsNullVerifier(opaque_auth? verifier)
        {
            return verifier is null
                || ((verifier.flavor ?? auth_flavor.AUTH_NONE) == auth_flavor.AUTH_NONE && (verifier.body is null || verifier.body.Length == 0));
        }

        private static RpcMessageEnvelope CreateRejection(uint xid, auth_stat status)
        {
            return RpcMessageFactory.CreateRejectedReply(xid: xid, status: reject_stat.AUTH_ERROR, authenticationStatus: status);
        }

        private static RpcMessageEnvelope CreateGarbageArgumentsReply(RpcMessageEnvelope request)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.GARBAGE_ARGS);
        }

        private static async Task<RpcMessageEnvelope> BuildInitReplyAsync(
            RpcMessageEnvelope request,
            RpcSecGssCredentialBody body,
            byte[] inboundToken,
            RpcSecGssAuthenticator authenticator,
            IRpcSecGssMechanism mechanism,
            CancellationToken cancellationToken)
        {
            bool isContinuation = body.Procedure == RpcSecGssProcedure.ContinueInit;
            uint window = authenticator.SequenceWindowSize;
            RpcSecGssAcceptResult? acceptResult;
            try
            {
                acceptResult = await OpenNfsServerInstrumentation.TrackBackendValueAsync(
                    OpenNfsTelemetryNames.CapabilityGssMechanism,
                    "accept_security_context",
                    mechanism,
                    inboundToken,
                    (host, token) => host is IRpcSecGssConnectionAwareMechanism aware
                        ? aware.AcceptSecurityContextAsync(new RpcSecGssAcceptRequest(body.ContextHandle, token, request.Connection, request.Connection?.SecurityExportHint), cancellationToken)
                        : host.AcceptSecurityContextAsync(body.ContextHandle, token, cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                acceptResult = null;
            }

            // RFC 2203 Section 5.2.2: the handle "will not change for the duration of the context, including responses to
            // RPCSEC_GSS_CONTINUE_INIT".
            ReadOnlyMemory<byte> handle = isContinuation ? body.ContextHandle : (acceptResult?.ContextHandle ?? ReadOnlyMemory<byte>.Empty);
            RpcSecGssMajorStatus major = acceptResult?.MajorStatus ?? RpcSecGssMajorStatus.Failure;
            uint minor = acceptResult?.MinorStatus ?? 0U;
            bool handleUsable = !handle.IsEmpty && handle.Length <= RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength - 20;

            if (acceptResult is not null && handleUsable && major == RpcSecGssMajorStatus.ContinueNeeded)
            {
                // The mechanism expects another token: keep the context in creation so CONTINUE_INIT can find it. The
                // verifier of anything but GSS_S_COMPLETE is the NULL verifier (Section 5.2.3.1).
                authenticator.ContextStore.Register(new RpcSecGssContext(
                    handle,
                    mechanism.MechanismName,
                    string.Empty,
                    new RpcSecGssSequenceWindow(window),
                    isEstablished: false));
                return CreateInitReply(request, new RpcSecGssInitResult(handle, major, minor, window, acceptResult.OutboundToken), null);
            }

            if (acceptResult is not null && handleUsable && major == RpcSecGssMajorStatus.Complete)
            {
                // Section 5.2.3.1: with GSS_S_COMPLETE the verifier is the checksum of seq_window in network order, QOP 0.
                byte[]? windowChecksum = await TryComputeMicAsync(mechanism, handle, RpcSecGssVerifierCodec.WriteUnsignedInteger(window), cancellationToken).ConfigureAwait(false);
                if (windowChecksum is not null && windowChecksum.Length <= RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength)
                {
                    authenticator.ContextStore.Register(new RpcSecGssContext(
                        handle,
                        mechanism.MechanismName,
                        acceptResult.InitiatorPrincipal ?? string.Empty,
                        new RpcSecGssSequenceWindow(window),
                        isEstablished: true)
                    {
                        InitiatorRealm = acceptResult.InitiatorRealm,
                        ServicePrincipal = acceptResult.ServicePrincipal,
                    });
                    return CreateInitReply(
                        request,
                        new RpcSecGssInitResult(handle, major, minor, window, acceptResult.OutboundToken),
                        RpcSecGssVerifierCodec.WriteReplyVerifier(windowChecksum));
                }

                major = RpcSecGssMajorStatus.Failure;
            }
            else if (major == RpcSecGssMajorStatus.Complete || major == RpcSecGssMajorStatus.ContinueNeeded)
            {
                // A mechanism that reports success without a usable handle has failed.
                major = RpcSecGssMajorStatus.Failure;
            }

            // Section 5.2.3.1: when creation fails, handle and gss_token are NULL; the server keeps nothing for it.
            if (!handle.IsEmpty)
            {
                authenticator.ContextStore.Remove(handle);
                await TryDeleteContextAsync(mechanism, handle).ConfigureAwait(false);
            }

            return CreateInitReply(
                request,
                new RpcSecGssInitResult(ReadOnlyMemory<byte>.Empty, major, minor, window, ReadOnlyMemory<byte>.Empty),
                null);
        }

        private static RpcMessageEnvelope CreateInitReply(RpcMessageEnvelope request, RpcSecGssInitResult result, opaque_auth? verifier)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS,
                verifier: verifier,
                procedurePayload: RpcSecGssInitResultCodec.Write(result));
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
