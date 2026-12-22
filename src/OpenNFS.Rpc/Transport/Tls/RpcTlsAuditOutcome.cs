namespace OpenNFS.Rpc.Transport.Tls
{
    /// <summary>
    /// Classifies an RPC-with-TLS security mode selection on one connection, for the audit log that RFC 9289 Section 6.1
    /// requires.
    /// </summary>
    public enum RpcTlsAuditOutcome
    {
        /// <summary>
        /// The client probed with AUTH_TLS and the TLS handshake completed; the connection is now TLS protected.
        /// </summary>
        Established = 0,

        /// <summary>
        /// The client probed with AUTH_TLS, but the TLS handshake failed or timed out; the connection was closed.
        /// </summary>
        HandshakeFailed = 1,

        /// <summary>
        /// The client probed with AUTH_TLS, but TLS is not configured on this server, so the reply did not carry the
        /// STARTTLS verifier and the connection continues in cleartext.
        /// </summary>
        NotOffered = 2,

        /// <summary>
        /// The listener requires TLS and the client sent an RPC call before establishing a TLS session; the call was
        /// rejected with <c>AUTH_ERROR</c> and <c>AUTH_TOOWEAK</c>. Reported once per connection.
        /// </summary>
        CleartextRefused = 3,

        /// <summary>
        /// The client sent its first RPC call in cleartext on a listener that does not require TLS; the connection
        /// continues in cleartext. Reported once per connection.
        /// </summary>
        Cleartext = 4,
    }
}
