namespace OpenNFS.Rpc.Transport.Tls
{
    /// <summary>
    /// Selects whether an RPC-with-TLS server accepts clients that present no certificate (RFC 9289 Section 4.2).
    /// </summary>
    /// <remarks>
    /// In both modes the server requests a certificate from every client during the handshake, as RFC 9289 Section 4.2
    /// requires, and a certificate that the client does present is always validated: a certificate that fails validation
    /// rejects the association in either mode.
    /// </remarks>
    public enum RpcTlsClientCertificateMode
    {
        /// <summary>
        /// Server-only host authentication: a client may connect without a certificate and is then anonymous.
        /// This is the mode used by the Linux client with <c>xprtsec=tls</c>.
        /// </summary>
        Optional = 0,

        /// <summary>
        /// Mutual host authentication: a client that presents no valid certificate is rejected during the handshake.
        /// This is the mode used by the Linux client with <c>xprtsec=mtls</c>.
        /// </summary>
        Required = 1,
    }
}
