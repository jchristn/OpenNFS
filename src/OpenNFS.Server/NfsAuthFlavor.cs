namespace OpenNFS.Server
{
    /// <summary>
    /// ONC RPC authentication flavor of a protocol request (RFC 5531 section 8.2 and the IANA RPC authentication registry).
    /// Values are the on-the-wire flavor numbers; a flavor without a named member is still reported by its number.
    /// </summary>
    public enum NfsAuthFlavor : uint
    {
        /// <summary>
        /// <c>AUTH_NONE</c> (0): no credentials.
        /// </summary>
        None = 0,

        /// <summary>
        /// <c>AUTH_SYS</c> (1): UNIX-style credentials, see <see cref="NfsCallerContext.AuthSys"/>.
        /// </summary>
        Sys = 1,

        /// <summary>
        /// <c>AUTH_SHORT</c> (2): server-issued shorthand for earlier credentials.
        /// </summary>
        Short = 2,

        /// <summary>
        /// <c>AUTH_DH</c> (3): Diffie-Hellman credentials.
        /// </summary>
        Dh = 3,

        /// <summary>
        /// <c>RPCSEC_GSS</c> (6): RFC 2203 GSS-API credentials, see <see cref="NfsCallerContext.GssPrincipal"/>.
        /// </summary>
        RpcSecGss = 6,

        /// <summary>
        /// <c>AUTH_TLS</c> (7): the RFC 9289 STARTTLS probe flavor.
        /// </summary>
        Tls = 7,
    }
}
