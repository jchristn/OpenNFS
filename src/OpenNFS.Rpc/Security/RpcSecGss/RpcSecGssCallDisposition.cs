namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// The disposition of an RPCSEC_GSS-aware credential evaluation: the dispatcher should continue to its own procedure
    /// dispatch (with optional authenticated identity attached), send the supplied reply directly back to the caller, or
    /// send nothing at all (<see cref="IsDiscarded"/>, RFC 2203 Section 5.3.3.1).
    /// </summary>
    public sealed class RpcSecGssCallDisposition
    {
        private RpcSecGssCallDisposition(
            bool continueProcessing,
            RpcMessageEnvelope? reply,
            RpcSecGssAuthenticatedCall? authenticatedCall)
        {
            ContinueProcessing = continueProcessing;
            Reply = reply;
            AuthenticatedCall = authenticatedCall;
        }

        private RpcSecGssCallDisposition(RpcSecGssAuthenticatedCall authenticatedCall, ReadOnlyMemory<byte> procedurePayload)
            : this(continueProcessing: true, reply: null, authenticatedCall: authenticatedCall)
        {
            HasProcedurePayload = true;
            ProcedurePayload = procedurePayload;
        }

        /// <summary>
        /// Gets a value indicating whether the dispatcher should continue to procedure dispatch.
        /// When <c>true</c>, <see cref="Reply"/> is null. When <c>false</c>, <see cref="Reply"/> is the
        /// reply the dispatcher must return as-is.
        /// </summary>
        public bool ContinueProcessing { get; }

        /// <summary>
        /// Gets a value indicating whether the call must be silently discarded: no reply of any kind is sent. RFC 2203
        /// Section 5.3.3.1 requires this for a DATA or DESTROY request whose sequence number is below the window or was
        /// already seen. When <c>true</c>, <see cref="ContinueProcessing"/> is <c>false</c> and <see cref="Reply"/> is <c>null</c>.
        /// </summary>
        public bool IsDiscarded { get; private set; }

        /// <summary>
        /// Gets the reply to send back to the caller when <see cref="ContinueProcessing"/> is <c>false</c>; <c>null</c> when
        /// <see cref="IsDiscarded"/> is <c>true</c>.
        /// </summary>
        public RpcMessageEnvelope? Reply { get; }

        /// <summary>
        /// Gets the authenticated call context when <see cref="ContinueProcessing"/> is <c>true</c>
        /// and the inbound credential was an RPCSEC_GSS DATA call. Null for non-RPCSEC_GSS calls.
        /// </summary>
        public RpcSecGssAuthenticatedCall? AuthenticatedCall { get; }

        /// <summary>
        /// Gets a value indicating whether <see cref="ProcedurePayload"/> replaces the request's procedure payload: true
        /// for an RPCSEC_GSS DATA call with the integrity or privacy service, whose procedure arguments are the verified or
        /// unwrapped body with its sequence number removed (RFC 2203 Section 5.3.2).
        /// </summary>
        public bool HasProcedurePayload { get; }

        /// <summary>
        /// Gets the procedure arguments to dispatch when <see cref="HasProcedurePayload"/> is true; empty otherwise.
        /// </summary>
        public ReadOnlyMemory<byte> ProcedurePayload { get; }

        /// <summary>
        /// Builds a "continue to dispatch" disposition with no authenticated identity attached. Used
        /// for non-RPCSEC_GSS credentials.
        /// </summary>
        /// <returns>The disposition.</returns>
        public static RpcSecGssCallDisposition Continue()
        {
            return new RpcSecGssCallDisposition(continueProcessing: true, reply: null, authenticatedCall: null);
        }

        /// <summary>
        /// Builds a "continue to dispatch" disposition with an authenticated RPCSEC_GSS DATA call.
        /// </summary>
        /// <param name="authenticatedCall">The authenticated call.</param>
        /// <returns>The disposition.</returns>
        public static RpcSecGssCallDisposition Continue(RpcSecGssAuthenticatedCall authenticatedCall)
        {
            ArgumentNullException.ThrowIfNull(authenticatedCall);
            return new RpcSecGssCallDisposition(continueProcessing: true, reply: null, authenticatedCall: authenticatedCall);
        }

        /// <summary>
        /// Builds a "continue to dispatch" disposition for an RPCSEC_GSS DATA call whose procedure arguments came out of an
        /// integrity or privacy body.
        /// </summary>
        /// <param name="authenticatedCall">The authenticated call.</param>
        /// <param name="procedurePayload">The procedure arguments to dispatch in place of the request's payload.</param>
        /// <returns>The disposition.</returns>
        public static RpcSecGssCallDisposition Continue(RpcSecGssAuthenticatedCall authenticatedCall, ReadOnlyMemory<byte> procedurePayload)
        {
            ArgumentNullException.ThrowIfNull(authenticatedCall);
            return new RpcSecGssCallDisposition(authenticatedCall, procedurePayload);
        }

        /// <summary>
        /// Returns <paramref name="request"/>, or a copy of it carrying <see cref="ProcedurePayload"/> when
        /// <see cref="HasProcedurePayload"/> is true, for the dispatcher to decode.
        /// </summary>
        /// <param name="request">The call as received.</param>
        /// <returns>The call to dispatch.</returns>
        public RpcMessageEnvelope ApplyTo(RpcMessageEnvelope request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return HasProcedurePayload
                ? new RpcMessageEnvelope(request.Header, ProcedurePayload, request.RequesterIdentity, request.Connection)
                : request;
        }

        /// <summary>
        /// Builds a "send no reply" disposition (RFC 2203 Section 5.3.3.1).
        /// </summary>
        /// <returns>The disposition.</returns>
        public static RpcSecGssCallDisposition Discard()
        {
            RpcSecGssCallDisposition disposition = new RpcSecGssCallDisposition(continueProcessing: false, reply: null, authenticatedCall: null);
            disposition.IsDiscarded = true;
            return disposition;
        }

        /// <summary>
        /// Builds a "send reply directly" disposition.
        /// </summary>
        /// <param name="replyEnvelope">The reply to send back to the caller.</param>
        /// <returns>The disposition.</returns>
        public static RpcSecGssCallDisposition WithReply(RpcMessageEnvelope replyEnvelope)
        {
            ArgumentNullException.ThrowIfNull(replyEnvelope);
            return new RpcSecGssCallDisposition(continueProcessing: false, reply: replyEnvelope, authenticatedCall: null);
        }
    }
}
