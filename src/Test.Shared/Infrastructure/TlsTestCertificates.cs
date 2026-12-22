namespace Test.Shared.Infrastructure
{
    using System;
    using System.Net;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport.Tls;

    /// <summary>
    /// Test PKI for RPC-with-TLS: one certification authority that issues the server certificate (localhost, 127.0.0.1) and
    /// a client certificate, and an unrelated authority that issues an untrusted client certificate. Also probes whether the
    /// platform TLS stack can run TLS 1.3, which RFC 9289 Section 5 requires.
    /// </summary>
    internal static class TlsTestCertificates
    {
        private const string RpcTlsClientEku = "1.3.6.1.5.5.7.3.33";
        private const string RpcTlsServerEku = "1.3.6.1.5.5.7.3.34";
        private const string ClientAuthEku = "1.3.6.1.5.5.7.3.2";
        private const string ServerAuthEku = "1.3.6.1.5.5.7.3.1";

        private static readonly Lazy<X509Certificate2> CaValue = new Lazy<X509Certificate2>(() => CreateAuthority("CN=OpenNFS Test RPC-with-TLS CA"));
        private static readonly Lazy<X509Certificate2> OtherCaValue = new Lazy<X509Certificate2>(() => CreateAuthority("CN=OpenNFS Untrusted Test CA"));
        private static readonly Lazy<X509Certificate2> ServerValue = new Lazy<X509Certificate2>(() => CreateLeaf(CaValue.Value, "CN=localhost", isServer: true));
        private static readonly Lazy<X509Certificate2> ClientValue = new Lazy<X509Certificate2>(() => CreateLeaf(CaValue.Value, "CN=opennfs-test-client", isServer: false));
        private static readonly Lazy<X509Certificate2> UntrustedClientValue = new Lazy<X509Certificate2>(() => CreateLeaf(OtherCaValue.Value, "CN=opennfs-untrusted-client", isServer: false));
        private static readonly Lazy<string?> Tls13UnavailableReason = new Lazy<string?>(ProbeTls13, LazyThreadSafetyMode.ExecutionAndPublication);

        internal static X509Certificate2 Authority => CaValue.Value;

        internal static X509Certificate2 Server => ServerValue.Value;

        internal static X509Certificate2 Client => ClientValue.Value;

        internal static X509Certificate2 UntrustedClient => UntrustedClientValue.Value;

        /// <summary>
        /// Gets null when the platform can run a TLS 1.3 server and client, otherwise the precise reason it cannot.
        /// </summary>
        internal static string? PlatformSkipReason => Tls13UnavailableReason.Value;

        internal static X509ChainPolicy CreateTrustPolicy()
        {
            X509ChainPolicy policy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
            };
            policy.CustomTrustStore.Add(Authority);
            return policy;
        }

        internal static RpcTlsServerOptions CreateServerOptions(RpcTlsClientCertificateMode mode = RpcTlsClientCertificateMode.Optional)
        {
            return new RpcTlsServerOptions(Server)
            {
                ClientCertificateMode = mode,
                ClientCertificateChainPolicy = CreateTrustPolicy(),
                HandshakeTimeout = TimeSpan.FromSeconds(10),
            };
        }

        internal static RpcTlsClientOptions CreateClientOptions(X509Certificate2? clientCertificate = null)
        {
            return new RpcTlsClientOptions("localhost")
            {
                ClientCertificate = clientCertificate,
                ServerCertificateChainPolicy = CreateTrustPolicy(),
                HandshakeTimeout = TimeSpan.FromSeconds(10),
            };
        }

        internal static SslClientAuthenticationOptions CreateRawClientOptions(SslProtocols protocols = SslProtocols.Tls13, X509Certificate2? clientCertificate = null)
        {
            SslClientAuthenticationOptions options = new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                EnabledSslProtocols = protocols,
                ApplicationProtocols = new System.Collections.Generic.List<SslApplicationProtocol> { new SslApplicationProtocol("sunrpc") },
                CertificateChainPolicy = CreateTrustPolicy(),
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            };
            if (clientCertificate is not null)
            {
                options.ClientCertificates = new X509CertificateCollection { clientCertificate };
                options.LocalCertificateSelectionCallback = (sender, host, local, remote, issuers) => clientCertificate;
            }

            return options;
        }

        private static X509Certificate2 CreateAuthority(string subject)
        {
            using RSA key = RSA.Create(2048);
            CertificateRequest request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            using X509Certificate2 created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            return Reload(created);
        }

        private static X509Certificate2 CreateLeaf(X509Certificate2 issuer, string subject, bool isServer)
        {
            using RSA key = RSA.Create(2048);
            CertificateRequest request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            OidCollection usages = new OidCollection
            {
                new Oid(isServer ? ServerAuthEku : ClientAuthEku),
                new Oid(isServer ? RpcTlsServerEku : RpcTlsClientEku),
            };
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, false));
            if (isServer)
            {
                SubjectAlternativeNameBuilder names = new SubjectAlternativeNameBuilder();
                names.AddDnsName("localhost");
                names.AddDnsName("host.docker.internal");
                names.AddIpAddress(IPAddress.Loopback);
                request.CertificateExtensions.Add(names.Build());
            }

            byte[] serial = new byte[12];
            RandomNumberGenerator.Fill(serial);
            serial[0] &= 0x7F;
            using X509Certificate2 signed = request.Create(issuer, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMonths(6), serial);
            using X509Certificate2 withKey = signed.CopyWithPrivateKey(key);
            return Reload(withKey);
        }

        private static X509Certificate2 Reload(X509Certificate2 certificate)
        {
            byte[] pkcs12 = certificate.Export(X509ContentType.Pkcs12);
#if NET9_0_OR_GREATER
            return X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.Exportable);
#else
            return new X509Certificate2(pkcs12, (string?)null, X509KeyStorageFlags.Exportable);
#endif
        }

        private static string? ProbeTls13()
        {
            if (OperatingSystem.IsMacOS())
            {
                return "The .NET TLS stack on macOS (Secure Transport / Network.framework) does not offer TLS 1.3 to SslStream, and RFC 9289 Section 5 forbids earlier versions; run the RPC-with-TLS handshake cases on Linux or Windows (for example scripts/interop/tls/run-tls-suites-in-linux.sh).";
            }

            try
            {
                return ProbeTls13Async().GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                return "The platform TLS stack could not complete a loopback TLS 1.3 handshake (RFC 9289 Section 5 forbids earlier versions): " + exception.GetType().Name + ": " + exception.Message;
            }
        }

        private static async Task<string?> ProbeTls13Async()
        {
            using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Task<string?> serverTask = Task.Run(async () =>
                {
                    using TcpClient accepted = await listener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
                    using SslStream serverStream = new SslStream(accepted.GetStream());
                    await serverStream.AuthenticateAsServerAsync(
                        new SslServerAuthenticationOptions
                        {
                            ServerCertificate = Server,
                            EnabledSslProtocols = SslProtocols.Tls13,
                        },
                        timeout.Token).ConfigureAwait(false);
                    return serverStream.SslProtocol == SslProtocols.Tls13 ? null : "negotiated " + serverStream.SslProtocol;
                });

                using TcpClient client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
                using SslStream clientStream = new SslStream(client.GetStream());
                try
                {
                    await clientStream.AuthenticateAsClientAsync(
                        new SslClientAuthenticationOptions
                        {
                            TargetHost = "localhost",
                            EnabledSslProtocols = SslProtocols.Tls13,
                            RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => true,
                        },
                        timeout.Token).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    return "The platform TLS stack on " + System.Runtime.InteropServices.RuntimeInformation.OSDescription
                        + " does not offer TLS 1.3, which RFC 9289 Section 5 requires (" + exception.GetBaseException().Message
                        + "). The .NET TLS stack on macOS has no TLS 1.3 support; run these cases on Linux or Windows.";
                }

                string? serverResult = await serverTask.ConfigureAwait(false);
                return serverResult is null ? null : "The loopback TLS probe " + serverResult + " instead of TLS 1.3.";
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
