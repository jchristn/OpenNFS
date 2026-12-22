namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.IO;

    /// <summary>
    /// The exception thrown by an RPC-with-TLS client when the AUTH_TLS probe is refused while TLS is required, or when the
    /// TLS handshake that follows the probe fails (RFC 9289 Section 4.1).
    /// </summary>
    public sealed class RpcTlsNegotiationException : IOException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsNegotiationException"/> class.
        /// </summary>
        /// <param name="message">The error message.</param>
        public RpcTlsNegotiationException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsNegotiationException"/> class.
        /// </summary>
        /// <param name="message">The error message.</param>
        /// <param name="innerException">The underlying failure.</param>
        public RpcTlsNegotiationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
