namespace OpenNFS.Rpc.Security.RpcSecGss
{
    /// <summary>
    /// Identifies the high-level outcome of an RPCSEC_GSS credential evaluation.
    /// </summary>
    public enum RpcSecGssAuthenticationOutcome
    {
        /// <summary>
        /// The credential was accepted; the call may continue.
        /// </summary>
        Accepted = 0,

        /// <summary>
        /// The credential is malformed or names an illegal control procedure, service or handle (RFC 2203 Section 5.3.3.3).
        /// <see cref="RpcSecGssAuthenticationResult.RejectionStatus"/> is <c>AUTH_BADCRED</c>, or <c>AUTH_REJECTEDCRED</c> for a
        /// creation request the server cannot continue (RFC 2203 Section 5.2.3.2).
        /// </summary>
        CredentialProblem = 1,

        /// <summary>
        /// The credential names a context the server does not hold or that is not established (<c>RPCSEC_GSS_CREDPROBLEM</c>),
        /// or a sequence number above MAXSEQ (<c>RPCSEC_GSS_CTXPROBLEM</c>), RFC 2203 Section 5.3.3.3.
        /// </summary>
        ContextProblem = 2,

        /// <summary>
        /// The server has no GSS-API mechanism configured. Maps to <c>AUTH_TOOWEAK</c>.
        /// </summary>
        MechanismUnavailable = 3,

        /// <summary>
        /// The credential references an unsupported RPCSEC_GSS protocol version: <c>AUTH_REJECTEDCRED</c> for a creation
        /// request (RFC 2203 Section 5.2.3.2), <c>AUTH_BADCRED</c> otherwise (RFC 2203 Section 5.3.3.3).
        /// </summary>
        VersionMismatch = 4,
    }
}
