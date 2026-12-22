namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.Security.Cryptography.X509Certificates;

    /// <summary>
    /// Configures the server side of RPC-with-TLS (RFC 9289): the server certificate, client certificate policy, handshake
    /// timeout, and the security mode audit callback.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When these options are configured, every TCP listener answers an AUTH_TLS probe (a NULL call with the AUTH_TLS
    /// credential, RFC 9289 Section 4.1) with the STARTTLS verifier and then upgrades the same connection to TLS in place.
    /// The handshake negotiates TLS 1.3 only (RFC 9289 Section 5), offers the ALPN identifier <c>sunrpc</c> (RFC 9289
    /// Section 7.2), and requests a certificate from every client (RFC 9289 Section 4.2); <see cref="ClientCertificateMode"/>
    /// decides whether a client without one is accepted.
    /// </para>
    /// <para>
    /// The platform TLS stack must support TLS 1.3 as a server: Linux with OpenSSL 1.1.1 or later, or Windows 11 and Windows
    /// Server 2022 or later. The macOS TLS stack used by .NET does not offer TLS 1.3, so on macOS every handshake fails and
    /// is reported as <see cref="RpcTlsAuditOutcome.HandshakeFailed"/>.
    /// </para>
    /// <para>
    /// Configure the instance before the server starts and do not change it afterward. Reading it from several connections
    /// at once is thread safe.
    /// </para>
    /// </remarks>
    public sealed class RpcTlsServerOptions
    {
        /// <summary>
        /// The ALPN protocol identifier for ONC RPC over TLS (RFC 9289 Section 7.2).
        /// </summary>
        public const string ApplicationProtocolName = "sunrpc";

        /// <summary>
        /// The default <see cref="HandshakeTimeout"/>: 30 seconds.
        /// </summary>
        public static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(30);

        /// <summary>
        /// The minimum <see cref="HandshakeTimeout"/>: 1 second.
        /// </summary>
        public static readonly TimeSpan MinimumHandshakeTimeout = TimeSpan.FromSeconds(1);

        /// <summary>
        /// The maximum <see cref="HandshakeTimeout"/>: 10 minutes.
        /// </summary>
        public static readonly TimeSpan MaximumHandshakeTimeout = TimeSpan.FromMinutes(10);

        private TimeSpan _HandshakeTimeout = DefaultHandshakeTimeout;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTlsServerOptions"/> class.
        /// </summary>
        /// <param name="serverCertificate">
        /// The server certificate, with its private key. RFC 9289 Section 5.2.1 asks for a subjectAltName that carries the
        /// DNS name (dNSName) or address (iPAddress) clients use to reach the server.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="serverCertificate"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="serverCertificate"/> has no private key.</exception>
        public RpcTlsServerOptions(X509Certificate2 serverCertificate)
        {
            ArgumentNullException.ThrowIfNull(serverCertificate);
            if (!serverCertificate.HasPrivateKey)
            {
                throw new ArgumentException(
                    "The RPC-with-TLS server certificate '" + serverCertificate.Subject + "' has no private key.",
                    nameof(serverCertificate));
            }

            ServerCertificate = serverCertificate;
        }

        /// <summary>
        /// Gets the server certificate. Never null.
        /// </summary>
        public X509Certificate2 ServerCertificate { get; }

        /// <summary>
        /// Gets or sets intermediate certificates sent with <see cref="ServerCertificate"/> so that clients can build the chain
        /// to their trust anchor. Default value: null (send only the server certificate).
        /// </summary>
        public X509Certificate2Collection? ServerCertificateChain { get; set; }

        /// <summary>
        /// Gets or sets whether clients must authenticate with a certificate.
        /// Default value: <see cref="RpcTlsClientCertificateMode.Optional"/>.
        /// </summary>
        public RpcTlsClientCertificateMode ClientCertificateMode { get; set; } = RpcTlsClientCertificateMode.Optional;

        /// <summary>
        /// Gets or sets the chain policy used to validate client certificates, for example a custom trust store that holds the
        /// certification authority that issues client certificates
        /// (<see cref="X509ChainPolicy.TrustMode"/> set to <see cref="X509ChainTrustMode.CustomRootTrust"/>).
        /// Default value: null (validate against the system trust store).
        /// </summary>
        public X509ChainPolicy? ClientCertificateChainPolicy { get; set; }

        /// <summary>
        /// Gets or sets a host callback that decides whether a presented client certificate is accepted.
        /// Default value: null, which accepts a certificate exactly when certification path validation reports no errors.
        /// </summary>
        /// <remarks>
        /// The callback runs during the handshake, once per connection that presents a certificate, and may run on several
        /// connections at once. Return true to accept the client, false to reject the association (RFC 9289 Section 4.2).
        /// An exception thrown by the callback rejects the association. The callback is not called when the client presents no
        /// certificate; <see cref="ClientCertificateMode"/> decides that case.
        /// </remarks>
        public Func<RpcTlsClientCertificateValidationContext, bool>? ClientCertificateValidator { get; set; }

        /// <summary>
        /// Gets or sets the longest time the TLS handshake may take after the STARTTLS reply is sent.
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
                if (value < MinimumHandshakeTimeout || value > MaximumHandshakeTimeout)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(HandshakeTimeout),
                        value,
                        "The RPC-with-TLS handshake timeout must be between " + MinimumHandshakeTimeout + " and " + MaximumHandshakeTimeout + ".");
                }

                _HandshakeTimeout = value;
            }
        }

        /// <summary>
        /// Gets or sets the callback that receives the security mode audit log (RFC 9289 Section 6.1): one record when a
        /// connection upgrades to TLS, fails its handshake, probes a server without TLS, or first sends a cleartext call.
        /// Default value: null (records are only counted in telemetry).
        /// </summary>
        /// <remarks>
        /// The callback runs on the connection's task and may run on several connections at once. Exceptions it throws are
        /// caught and ignored so that auditing never breaks a connection. Keep it fast.
        /// </remarks>
        public Action<RpcTlsAuditRecord>? AuditCallback { get; set; }

        /// <summary>
        /// Loads a server certificate and its private key from PEM files and returns options that use it.
        /// </summary>
        /// <param name="certificatePemPath">Path of the PEM file that holds the certificate, optionally followed by intermediates.</param>
        /// <param name="privateKeyPemPath">Path of the PEM file that holds the unencrypted private key, or null when it is in the certificate file.</param>
        /// <returns>The options.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="certificatePemPath"/> is empty.</exception>
        /// <exception cref="System.Security.Cryptography.CryptographicException">Thrown when the files cannot be parsed.</exception>
        public static RpcTlsServerOptions FromPemFiles(string certificatePemPath, string? privateKeyPemPath = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(certificatePemPath);
            using X509Certificate2 pemCertificate = X509Certificate2.CreateFromPemFile(certificatePemPath, privateKeyPemPath);

            // Re-import through PKCS#12 so the private key is usable by the TLS stack on every platform (Windows needs a
            // persisted key; an ephemeral PEM key cannot be used by SChannel).
            byte[] pkcs12 = pemCertificate.Export(X509ContentType.Pkcs12);
#if NET9_0_OR_GREATER
            X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(pkcs12, null);
#else
            X509Certificate2 certificate = new X509Certificate2(pkcs12);
#endif

            X509Certificate2Collection all = new X509Certificate2Collection();
            all.ImportFromPemFile(certificatePemPath);
            X509Certificate2Collection? intermediates = null;
            foreach (X509Certificate2 candidate in all)
            {
                if (string.Equals(candidate.Thumbprint, certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                intermediates ??= new X509Certificate2Collection();
                intermediates.Add(candidate);
            }

            return new RpcTlsServerOptions(certificate)
            {
                ServerCertificateChain = intermediates,
            };
        }
    }
}
