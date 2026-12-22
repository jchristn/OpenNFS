namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.IO;

    /// <summary>
    /// The outcome of <see cref="RpcTlsClient.StartTlsAsync"/>: the stream to carry RPC records from now on and the security
    /// of the connection.
    /// </summary>
    public sealed class RpcTlsClientConnection
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsClientConnection"/> class.
        /// </summary>
        /// <param name="stream">The stream to use for RPC records.</param>
        /// <param name="security">The negotiated security.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public RpcTlsClientConnection(Stream stream, RpcTransportSecurity security)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(security);
            Stream = stream;
            Security = security;
        }

        /// <summary>
        /// Gets the stream to use for RPC records: a TLS stream over the original stream when the upgrade happened, otherwise
        /// the original stream. Disposing it disposes the original stream.
        /// </summary>
        public Stream Stream { get; }

        /// <summary>
        /// Gets the negotiated security. <see cref="RpcTransportSecurity.IsTlsProtected"/> is false when the server did not
        /// offer TLS and <see cref="RpcTlsClientOptions.RequireTls"/> is false.
        /// </summary>
        public RpcTransportSecurity Security { get; }
    }
}
