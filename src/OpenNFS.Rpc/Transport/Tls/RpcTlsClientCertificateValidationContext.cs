namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.Net.Security;
    using System.Security.Cryptography.X509Certificates;

    /// <summary>
    /// Describes a client certificate presented during an RPC-with-TLS handshake, for a host callback that decides whether
    /// the client may connect (RFC 9289 Section 5.2.1).
    /// </summary>
    /// <remarks>
    /// <see cref="PolicyErrors"/> holds the outcome of the platform's certification path validation (RFC 5280 Section 6)
    /// against the trust configured in <see cref="RpcTlsServerOptions.ClientCertificateChainPolicy"/>, or against the system
    /// trust store when no policy is configured. A callback that accepts a certificate whose chain failed validation
    /// takes responsibility for that decision. RFC 9289 identifies a client by the pair of the certificate's serial number and
    /// issuer; see <see cref="X509Certificate.GetSerialNumberString"/> and <see cref="X509Certificate.Issuer"/>.
    /// </remarks>
    public sealed class RpcTlsClientCertificateValidationContext
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsClientCertificateValidationContext"/> class.
        /// </summary>
        /// <param name="certificate">The presented client certificate.</param>
        /// <param name="chain">The chain built for the certificate, or null when none was built.</param>
        /// <param name="policyErrors">The errors reported by certification path validation.</param>
        /// <param name="remoteEndpoint">The client's address and port, or null when unknown.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="certificate"/> is null.</exception>
        public RpcTlsClientCertificateValidationContext(
            X509Certificate2 certificate,
            X509Chain? chain,
            SslPolicyErrors policyErrors,
            string? remoteEndpoint)
        {
            ArgumentNullException.ThrowIfNull(certificate);
            Certificate = certificate;
            Chain = chain;
            PolicyErrors = policyErrors;
            RemoteEndpoint = remoteEndpoint;
        }

        /// <summary>
        /// Gets the presented client certificate. Never null.
        /// </summary>
        public X509Certificate2 Certificate { get; }

        /// <summary>
        /// Gets the chain built for the certificate, or null when none was built.
        /// </summary>
        public X509Chain? Chain { get; }

        /// <summary>
        /// Gets the errors reported by certification path validation. <see cref="SslPolicyErrors.None"/> means the chain is valid.
        /// </summary>
        public SslPolicyErrors PolicyErrors { get; }

        /// <summary>
        /// Gets the client's address and port, or null when unknown.
        /// </summary>
        public string? RemoteEndpoint { get; }
    }
}
