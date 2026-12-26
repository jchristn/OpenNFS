namespace OpenNFS.Rpc.Security.RpcSecGss
{
    /// <summary>
    /// Identifies the GSS-API major-status values surfaced by RPCSEC_GSS context establishment replies.
    /// </summary>
    /// <remarks>
    /// The numeric values are the C bindings of RFC 2744 Section 3.9.1: routine errors occupy bits 16 to 23 and
    /// supplementary information bits 0 to 15, so a value can combine one routine error with supplementary bits (for
    /// example <c>GSS_S_FAILURE | GSS_S_DUPLICATE_TOKEN</c>). RFC 2203 Section 5.2.3.1 returns the value in
    /// <c>rpc_gss_init_res.gss_major</c>; RFC 2743 Section 2.2.2 lists the values GSS_Accept_sec_context reports.
    /// </remarks>
    public enum RpcSecGssMajorStatus : uint
    {
        /// <summary>
        /// The context was established successfully. Corresponds to <c>GSS_S_COMPLETE</c>.
        /// </summary>
        Complete = 0,

        /// <summary>
        /// Another token round-trip is required to finish establishing the context. Corresponds to
        /// <c>GSS_S_CONTINUE_NEEDED</c> (supplementary bit 0).
        /// </summary>
        ContinueNeeded = 0x00000001,

        /// <summary>
        /// The token is a duplicate of one already processed (a replayed Kerberos authenticator). Corresponds to
        /// <c>GSS_S_DUPLICATE_TOKEN</c> (supplementary bit 1). RFC 2743 Section 2.2.2 makes it fatal for context
        /// acceptance; OpenNFS sends it together with <see cref="Failure"/>.
        /// </summary>
        DuplicateToken = 0x00000002,

        /// <summary>
        /// The token is too old to be checked for duplication. Corresponds to <c>GSS_S_OLD_TOKEN</c> (supplementary
        /// bit 2).
        /// </summary>
        OldToken = 0x00000004,

        /// <summary>
        /// The mechanism is not supported. Corresponds to <c>GSS_S_BAD_MECH</c> (routine error 1).
        /// </summary>
        BadMechanism = 0x00010000,

        /// <summary>
        /// The token carries an integrity check that does not verify (for Kerberos, a ticket or authenticator that
        /// does not decrypt with the key it names). Corresponds to <c>GSS_S_BAD_SIG</c> (routine error 6).
        /// </summary>
        BadSignature = 0x00060000,

        /// <summary>
        /// The acceptor holds no credential for the token (for Kerberos, no service key for the ticket's principal,
        /// realm, encryption type or key version). Corresponds to <c>GSS_S_NO_CRED</c> (routine error 7).
        /// </summary>
        NoCredentials = 0x00070000,

        /// <summary>
        /// The context handle is not valid. Corresponds to <c>GSS_S_NO_CONTEXT</c> (routine error 8).
        /// </summary>
        NoContext = 0x00080000,

        /// <summary>
        /// The supplied token is malformed. Corresponds to <c>GSS_S_DEFECTIVE_TOKEN</c> (routine error 9).
        /// </summary>
        DefectiveToken = 0x00090000,

        /// <summary>
        /// The credential the token refers to failed its consistency checks (for Kerberos, a ticket that is not yet
        /// valid or whose authenticator names another client). Corresponds to <c>GSS_S_DEFECTIVE_CREDENTIAL</c>
        /// (routine error 10).
        /// </summary>
        DefectiveCredential = 0x000A0000,

        /// <summary>
        /// The credential the token refers to has expired (for Kerberos, an expired ticket). Corresponds to
        /// <c>GSS_S_CREDENTIALS_EXPIRED</c> (routine error 11).
        /// </summary>
        CredentialsExpired = 0x000B0000,

        /// <summary>
        /// The context has expired. Corresponds to <c>GSS_S_CONTEXT_EXPIRED</c> (routine error 12).
        /// </summary>
        ContextExpired = 0x000C0000,

        /// <summary>
        /// Generic failure; the minor status names the mechanism's reason. Corresponds to <c>GSS_S_FAILURE</c>
        /// (routine error 13).
        /// </summary>
        Failure = 0x000D0000,

        /// <summary>
        /// No GSS-API mechanism is configured to handle this request. Corresponds to <c>GSS_S_UNAVAILABLE</c> (routine
        /// error 16).
        /// </summary>
        Unavailable = 0x00100000,
    }
}
