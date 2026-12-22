namespace OpenNFS.Rpc.Transport.Tls
{
    using System;

    /// <summary>
    /// One entry of the RPC-with-TLS security mode audit log (RFC 9289 Section 6.1).
    /// </summary>
    public sealed class RpcTlsAuditRecord
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsAuditRecord"/> class.
        /// </summary>
        /// <param name="outcome">The security mode selection.</param>
        /// <param name="listener">The listener name, for example <c>nfs</c>, <c>nfs3</c>, or <c>mount</c>.</param>
        /// <param name="remoteEndpoint">The client's address and port, or null when unknown.</param>
        /// <param name="security">The transport security in effect after the selection.</param>
        /// <param name="exception">The handshake failure, when <paramref name="outcome"/> is <see cref="RpcTlsAuditOutcome.HandshakeFailed"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="listener"/> or <paramref name="security"/> is null.</exception>
        public RpcTlsAuditRecord(
            RpcTlsAuditOutcome outcome,
            string listener,
            string? remoteEndpoint,
            RpcTransportSecurity security,
            Exception? exception)
        {
            ArgumentNullException.ThrowIfNull(listener);
            ArgumentNullException.ThrowIfNull(security);
            Outcome = outcome;
            Listener = listener;
            RemoteEndpoint = remoteEndpoint;
            Security = security;
            Exception = exception;
            TimestampUtc = DateTimeOffset.UtcNow;
        }

        /// <summary>
        /// Gets the security mode selection.
        /// </summary>
        public RpcTlsAuditOutcome Outcome { get; }

        /// <summary>
        /// Gets the listener name.
        /// </summary>
        public string Listener { get; }

        /// <summary>
        /// Gets the client's address and port, or null when unknown.
        /// </summary>
        public string? RemoteEndpoint { get; }

        /// <summary>
        /// Gets the transport security in effect after the selection. Never null.
        /// </summary>
        public RpcTransportSecurity Security { get; }

        /// <summary>
        /// Gets the handshake failure, or null.
        /// </summary>
        public Exception? Exception { get; }

        /// <summary>
        /// Gets the time the selection was made.
        /// </summary>
        public DateTimeOffset TimestampUtc { get; }
    }
}
