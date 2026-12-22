namespace OpenNFS.Server
{
    /// <summary>
    /// Identifies the network transport a protocol request arrived on.
    /// </summary>
    public enum NfsTransportKind
    {
        /// <summary>
        /// Plain TCP with RFC 5531 record marking.
        /// </summary>
        Tcp = 0,

        /// <summary>
        /// UDP datagrams.
        /// </summary>
        Udp = 1,

        /// <summary>
        /// TCP protected by RPC-with-TLS (RFC 9289). Set when the connection completed a TLS handshake after the
        /// <c>AUTH_TLS</c> probe; <see cref="NfsCallerContext.ClientCertificate"/> then carries the client certificate when one was presented.
        /// </summary>
        Tls = 2,
    }
}
