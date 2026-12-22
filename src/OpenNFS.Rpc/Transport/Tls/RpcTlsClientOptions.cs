namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.Net.Security;
    using System.Security.Cryptography.X509Certificates;

    /// <summary>
    /// Configures the client side of RPC-with-TLS (RFC 9289): the expected server name, server certificate trust, the
    /// client certificate for mutual authentication, and what to do when a server does not offer TLS.
    /// </summary>
    /// <remarks>
    /// The client sends the AUTH_TLS probe on every new TCP connection (RFC 9289 Section 4.1); when the reply carries the
    /// STARTTLS verifier it starts a TLS 1.3 handshake on the same connection with ALPN <c>sunrpc</c>. Configure the instance
    /// before the client connects and do not change it afterward.
    /// </remarks>
    public sealed class RpcTlsClientOptions
    {
        private TimeSpan _HandshakeTimeout = RpcTlsServerOptions.DefaultHandshakeTimeout;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsClientOptions"/> class.
        /// </summary>
        /// <param name="targetHost">
        /// The DNS name or IP address the server certificate must match (RFC 9289 Section 5.2.1): a dNSName or iPAddress
        /// subjectAltName.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="targetHost"/> is empty or whitespace.</exception>
        public RpcTlsClientOptions(string targetHost)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(targetHost);
            TargetHost = targetHost;
        }

        /// <summary>
        /// Gets the DNS name or IP address the server certificate must match. Never null.
        /// </summary>
        public string TargetHost { get; }

        /// <summary>
        /// Gets or sets the client certificate, with its private key, presented for mutual authentication.
        /// Default value: null (anonymous client, server-only host authentication).
        /// </summary>
        public X509Certificate2? ClientCertificate { get; set; }

        /// <summary>
        /// Gets or sets the chain policy used to validate the server certificate, for example a custom trust store that holds
        /// a private certification authority. Default value: null (validate against the system trust store).
        /// </summary>
        public X509ChainPolicy? ServerCertificateChainPolicy { get; set; }

        /// <summary>
        /// Gets or sets a callback that decides whether the server certificate is accepted. It receives the certificate, the
        /// chain, and the validation errors (including a name mismatch with <see cref="TargetHost"/>).
        /// Default value: null, which accepts the certificate exactly when validation reports no errors.
        /// </summary>
        public RemoteCertificateValidationCallback? ServerCertificateValidator { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether a server that does not offer TLS is an error.
        /// When true (the default), a probe reply without the STARTTLS verifier fails the connection, which protects against
        /// STRIPTLS (RFC 9289 Section 6.1.1). When false, the client continues in cleartext.
        /// Default value: <c>true</c>.
        /// </summary>
        public bool RequireTls { get; set; } = true;

        /// <summary>
        /// Gets or sets the longest time the probe and the TLS handshake may take together.
        /// Default value: 30 seconds. Minimum value: 1 second. Maximum value: 10 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the allowed range.</exception>
        public TimeSpan HandshakeTimeout
        {
            get
            {
                return _HandshakeTimeout;
            }

            set
            {
                if (value < RpcTlsServerOptions.MinimumHandshakeTimeout || value > RpcTlsServerOptions.MaximumHandshakeTimeout)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(HandshakeTimeout),
                        value,
                        "The RPC-with-TLS handshake timeout must be between " + RpcTlsServerOptions.MinimumHandshakeTimeout
                        + " and " + RpcTlsServerOptions.MaximumHandshakeTimeout + ".");
                }

                _HandshakeTimeout = value;
            }
        }
    }
}
