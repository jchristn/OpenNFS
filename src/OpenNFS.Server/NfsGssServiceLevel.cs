namespace OpenNFS.Server
{
    /// <summary>
    /// RPCSEC_GSS protection service applied to a request (RFC 2203 section 5, <c>rpc_gss_service_t</c>).
    /// </summary>
    public enum NfsGssServiceLevel
    {
        /// <summary>
        /// <c>rpc_gss_svc_none</c> (1): authentication only.
        /// </summary>
        None = 1,

        /// <summary>
        /// <c>rpc_gss_svc_integrity</c> (2): authentication plus integrity protection of the arguments and results.
        /// </summary>
        Integrity = 2,

        /// <summary>
        /// <c>rpc_gss_svc_privacy</c> (3): authentication plus encryption of the arguments and results.
        /// </summary>
        Privacy = 3,
    }
}
