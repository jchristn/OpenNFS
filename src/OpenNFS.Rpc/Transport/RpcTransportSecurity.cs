namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Net.Security;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;

    /// <summary>
    /// Describes how the transport connection that carries an RPC call is protected: in cleartext, or by an RPC-with-TLS
    /// session (RFC 9289) together with the negotiated protocol, cipher suite, and peer certificates.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server sets <see cref="Current"/> for every call it dispatches, so code that runs inside a call (a file system,
    /// an authorization hook, a caller-context builder) reads the security of the connection the call arrived on. Outside a
    /// call, and for calls that arrive over UDP or on a connection that never upgraded, <see cref="Current"/> returns
    /// <see cref="Cleartext"/>; it is never null.
    /// </para>
    /// <para>
    /// The certificates are owned by the connection and stay valid while the call runs; copy what you need (for example
    /// the thumbprint, the serial number and issuer, or the subject alternative names) instead of keeping the instance.
    /// Instances are immutable and thread safe.
    /// </para>
    /// </remarks>
    public sealed class RpcTransportSecurity
    {
        private static readonly AsyncLocal<RpcTransportSecurity?> CurrentValue = new AsyncLocal<RpcTransportSecurity?>();

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcTransportSecurity"/> class.
        /// </summary>
        /// <param name="isTlsProtected">True when the connection is protected by TLS.</param>
        /// <param name="protocol">The negotiated TLS protocol version, or <see cref="SslProtocols.None"/> for cleartext.</param>
        /// <param name="cipherSuite">The negotiated cipher suite, or null for cleartext.</param>
        /// <param name="applicationProtocol">The negotiated ALPN protocol identifier (RFC 9289 Section 7.2 names <c>sunrpc</c>), or null when none was negotiated.</param>
        /// <param name="clientCertificate">The certificate the client presented, or null when it presented none.</param>
        /// <param name="serverCertificate">The certificate the server presented, or null for cleartext.</param>
        public RpcTransportSecurity(
            bool isTlsProtected,
            SslProtocols protocol,
            TlsCipherSuite? cipherSuite,
            string? applicationProtocol,
            X509Certificate2? clientCertificate,
            X509Certificate2? serverCertificate)
        {
            IsTlsProtected = isTlsProtected;
            Protocol = protocol;
            CipherSuite = cipherSuite;
            ApplicationProtocol = string.IsNullOrEmpty(applicationProtocol) ? null : applicationProtocol;
            ClientCertificate = clientCertificate;
            ServerCertificate = serverCertificate;
        }

        /// <summary>
        /// Gets the value that describes a cleartext connection.
        /// </summary>
        public static RpcTransportSecurity Cleartext { get; } = new RpcTransportSecurity(false, SslProtocols.None, null, null, null, null);

        /// <summary>
        /// Gets the transport security of the connection that carries the RPC call being served on the current asynchronous
        /// flow, or <see cref="Cleartext"/> when there is none. Never null.
        /// </summary>
        public static RpcTransportSecurity Current
        {
            get
            {
                return CurrentValue.Value ?? Cleartext;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the connection is protected by TLS.
        /// </summary>
        public bool IsTlsProtected { get; }

        /// <summary>
        /// Gets the negotiated TLS protocol version (always <see cref="SslProtocols.Tls13"/> or later when TLS protected,
        /// RFC 9289 Section 5), or <see cref="SslProtocols.None"/> for cleartext.
        /// </summary>
        public SslProtocols Protocol { get; }

        /// <summary>
        /// Gets the negotiated cipher suite, or null for cleartext.
        /// </summary>
        public TlsCipherSuite? CipherSuite { get; }

        /// <summary>
        /// Gets the negotiated ALPN protocol identifier, or null when none was negotiated.
        /// </summary>
        public string? ApplicationProtocol { get; }

        /// <summary>
        /// Gets the certificate the client presented and the server validated, or null when the client presented none
        /// (server-only host authentication, RFC 9289 Section 4.2) or the connection is in cleartext.
        /// </summary>
        public X509Certificate2? ClientCertificate { get; }

        /// <summary>
        /// Gets the certificate the server presented, or null for cleartext.
        /// </summary>
        public X509Certificate2? ServerCertificate { get; }

        /// <summary>
        /// Gets a value indicating whether the client authenticated with a certificate (mutual host authentication).
        /// </summary>
        public bool IsClientAuthenticated
        {
            get
            {
                return IsTlsProtected && ClientCertificate is not null;
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            if (!IsTlsProtected)
            {
                return "cleartext";
            }

            return Protocol + " " + (CipherSuite?.ToString() ?? "unknown-cipher")
                + (ClientCertificate is null ? " (anonymous client)" : " (client " + ClientCertificate.Subject + ")");
        }

        internal static void SetCurrent(RpcTransportSecurity? security)
        {
            CurrentValue.Value = security;
        }

        internal static RpcTransportSecurity FromSslStream(SslStream stream, bool isServer)
        {
            ArgumentNullException.ThrowIfNull(stream);
            X509Certificate2? local = ToCertificate2(stream.LocalCertificate);
            X509Certificate2? remote = ToCertificate2(stream.RemoteCertificate);
            string applicationProtocol = stream.NegotiatedApplicationProtocol.ToString();
            return new RpcTransportSecurity(
                isTlsProtected: true,
                protocol: stream.SslProtocol,
                cipherSuite: stream.NegotiatedCipherSuite,
                applicationProtocol: applicationProtocol,
                clientCertificate: isServer ? remote : local,
                serverCertificate: isServer ? local : remote);
        }

        private static X509Certificate2? ToCertificate2(X509Certificate? certificate)
        {
            if (certificate is null)
            {
                return null;
            }

            return certificate as X509Certificate2 ?? new X509Certificate2(certificate);
        }
    }
}
