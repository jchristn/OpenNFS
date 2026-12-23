namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using OpenNFS.Rpc.Generated;

    /// <summary>
    /// Evaluates an inbound RPCSEC_GSS credential envelope against the server's context store and
    /// configured mechanism availability.
    /// </summary>
    /// <remarks>
    /// The authenticator does not perform GSS-API cryptography and does not move the sequence window. It enforces the
    /// RFC 2203 credential rules: supported version, recognized procedure and service, a handle that names a context in
    /// the right state, and a sequence number not above MAXSEQ; and it rejects every RPCSEC_GSS call with
    /// <c>AUTH_TOOWEAK</c> when no mechanism is registered. Header checksum verification, the sequence window (which RFC
    /// 2203 Section 5.3.3.1 moves only after the checksum verified) and wrap/unwrap are done by
    /// <see cref="RpcSecGssCallProcessor"/>. Thread safe.
    /// </remarks>
    public sealed class RpcSecGssAuthenticator
    {
        private readonly IRpcSecGssContextStore contextStore;
        private readonly bool isMechanismRegistered;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssAuthenticator"/> class whose contexts use a sequence window
        /// of <see cref="RpcSecGssServerOptions.DefaultSequenceWindowSize"/>.
        /// </summary>
        /// <param name="contextStore">The server-side context store.</param>
        /// <param name="isMechanismRegistered">
        /// Indicates whether at least one <see cref="IRpcSecGssMechanism"/> is registered. When
        /// <c>false</c>, RPCSEC_GSS calls are rejected with <see cref="auth_stat.AUTH_TOOWEAK"/>.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="contextStore"/> is <c>null</c>.</exception>
        public RpcSecGssAuthenticator(IRpcSecGssContextStore contextStore, bool isMechanismRegistered)
            : this(contextStore, isMechanismRegistered, RpcSecGssServerOptions.DefaultSequenceWindowSize)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssAuthenticator"/> class.
        /// </summary>
        /// <param name="contextStore">The server-side context store.</param>
        /// <param name="isMechanismRegistered">
        /// Indicates whether at least one <see cref="IRpcSecGssMechanism"/> is registered. When
        /// <c>false</c>, RPCSEC_GSS calls are rejected with <see cref="auth_stat.AUTH_TOOWEAK"/>.
        /// </param>
        /// <param name="sequenceWindowSize">
        /// The sequence window each new context advertises and enforces. Minimum:
        /// <see cref="RpcSecGssServerOptions.MinimumSequenceWindowSize"/>. Maximum: <see cref="RpcSecGssServerOptions.MaximumSequenceWindowSize"/>.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="contextStore"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequenceWindowSize"/> is outside the documented range.</exception>
        public RpcSecGssAuthenticator(IRpcSecGssContextStore contextStore, bool isMechanismRegistered, uint sequenceWindowSize)
        {
            ArgumentNullException.ThrowIfNull(contextStore);
            if (sequenceWindowSize < RpcSecGssServerOptions.MinimumSequenceWindowSize || sequenceWindowSize > RpcSecGssServerOptions.MaximumSequenceWindowSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sequenceWindowSize),
                    sequenceWindowSize,
                    "The RPCSEC_GSS sequence window must be between " + RpcSecGssServerOptions.MinimumSequenceWindowSize
                    + " and " + RpcSecGssServerOptions.MaximumSequenceWindowSize + ".");
            }

            this.contextStore = contextStore;
            this.isMechanismRegistered = isMechanismRegistered;
            SequenceWindowSize = sequenceWindowSize;
        }

        /// <summary>
        /// Gets the server-side context store.
        /// </summary>
        public IRpcSecGssContextStore ContextStore => contextStore;

        /// <summary>
        /// Gets a value indicating whether a mechanism is registered.
        /// </summary>
        public bool IsMechanismRegistered => isMechanismRegistered;

        /// <summary>
        /// Gets the sequence window each new context advertises (RFC 2203 Section 5.2.3.1) and enforces (Section 5.3.3.1).
        /// </summary>
        public uint SequenceWindowSize { get; }

        /// <summary>
        /// Evaluates <paramref name="credential"/> against the server's policy and context store.
        /// </summary>
        /// <param name="credential">The inbound credential envelope.</param>
        /// <returns>
        /// The authentication result. For RPCSEC_GSS_CONTINUE_INIT the result carries the context still in creation; for
        /// RPCSEC_GSS_DATA and RPCSEC_GSS_DESTROY it carries the established context. The sequence window is not touched.
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="credential"/> is <c>null</c>.</exception>
        public RpcSecGssAuthenticationResult Evaluate(opaque_auth credential)
        {
            ArgumentNullException.ThrowIfNull(credential);

            if (!isMechanismRegistered)
            {
                // RFC 5531 Section 9: AUTH_TOOWEAK, "rejected for security reasons"; RFC 2623 Section 2.2.1.
                return RpcSecGssAuthenticationResult.Reject(
                    RpcSecGssAuthenticationOutcome.MechanismUnavailable,
                    auth_stat.AUTH_TOOWEAK);
            }

            RpcSecGssCredentialBody body;
            try
            {
                body = RpcSecGssCredentialCodec.Read(credential);
            }
            catch (RpcSecGssCodecException)
            {
                // RFC 2203 Section 5.3.3.3: a bad length, an illegal control procedure or an illegal service is AUTH_BADCRED.
                return RpcSecGssAuthenticationResult.Reject(
                    RpcSecGssAuthenticationOutcome.CredentialProblem,
                    auth_stat.AUTH_BADCRED);
            }

            bool isCreation = body.Procedure == RpcSecGssProcedure.Init || body.Procedure == RpcSecGssProcedure.ContinueInit;
            if (body.Version != RpcSecGssProtocolConstants.Version)
            {
                // RFC 2203 Section 5.2.3.2: a creation request with an unsupported version is AUTH_REJECTEDCRED; Section 5.3.3.3:
                // any other request is AUTH_BADCRED.
                return RpcSecGssAuthenticationResult.Reject(
                    RpcSecGssAuthenticationOutcome.VersionMismatch,
                    isCreation ? auth_stat.AUTH_REJECTEDCRED : auth_stat.AUTH_BADCRED);
            }

            RpcSecGssContext? context;
            switch (body.Procedure)
            {
                case RpcSecGssProcedure.Init:
                    // RFC 2203 Section 5.2.2: the first creation request carries a NULL handle.
                    if (!body.ContextHandle.IsEmpty)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.CredentialProblem,
                            auth_stat.AUTH_BADCRED);
                    }

                    return RpcSecGssAuthenticationResult.Accept(body, null);

                case RpcSecGssProcedure.ContinueInit:
                    // RFC 2203 Section 5.2.2: a later creation request echoes the handle the server returned, so one
                    // without a handle is a malformed credential (AUTH_BADCRED, as for INIT carrying a handle).
                    if (body.ContextHandle.IsEmpty)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.CredentialProblem,
                            auth_stat.AUTH_BADCRED);
                    }

                    // A handle with no context in creation means the client must start over (AUTH_REJECTEDCRED); Section
                    // 5.2.3.2: neither RPCSEC_GSS_CREDPROBLEM nor RPCSEC_GSS_CTXPROBLEM may answer a creation request.
                    if (!contextStore.TryGet(body.ContextHandle, out context)
                        || context is null)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.CredentialProblem,
                            auth_stat.AUTH_REJECTEDCRED);
                    }

                    if (context.IsEstablished)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.CredentialProblem,
                            auth_stat.AUTH_BADCRED);
                    }

                    return RpcSecGssAuthenticationResult.Accept(body, context);

                case RpcSecGssProcedure.Data:
                case RpcSecGssProcedure.Destroy:
                    // RFC 2203 Section 5.2.3.1: every context handle is non-NULL, so a data or destroy request without
                    // one is a malformed credential, not a reference to a lost context (AUTH_BADCRED, Section 5.3.3.3).
                    if (body.ContextHandle.IsEmpty)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.CredentialProblem,
                            auth_stat.AUTH_BADCRED);
                    }

                    // RFC 2203 Section 5.3.3.3: no context for the handle is RPCSEC_GSS_CREDPROBLEM.
                    if (!contextStore.TryGet(body.ContextHandle, out context)
                        || context is null
                        || !context.IsEstablished)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.ContextProblem,
                            auth_stat.RPCSEC_GSS_CREDPROBLEM);
                    }

                    // RFC 2203 Section 5.3.3.3: a sequence number above the maximum is RPCSEC_GSS_CTXPROBLEM.
                    if (body.SequenceNumber > RpcSecGssProtocolConstants.MaximumSequenceNumber)
                    {
                        return RpcSecGssAuthenticationResult.Reject(
                            RpcSecGssAuthenticationOutcome.ContextProblem,
                            auth_stat.RPCSEC_GSS_CTXPROBLEM);
                    }

                    return RpcSecGssAuthenticationResult.Accept(body, context);

                default:
                    return RpcSecGssAuthenticationResult.Reject(
                        RpcSecGssAuthenticationOutcome.CredentialProblem,
                        auth_stat.AUTH_BADCRED);
            }
        }
    }
}
