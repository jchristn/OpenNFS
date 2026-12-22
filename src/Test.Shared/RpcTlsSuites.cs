namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.TransportSuiteSupport;

    /// <summary>
    /// RPC-with-TLS (RFC 9289) suites: the AUTH_TLS probe, the in-place TLS 1.3 upgrade, mutual TLS, listeners that require
    /// TLS, the transport security exposed to the current call, and the OpenNFS.Client side of the same exchange.
    /// </summary>
    internal static class RpcTlsSuites
    {
        private const string SuiteId = "RpcTlsSuites";
        private const uint NfsV3 = 3;
        private const uint NfsV3GetAttr = 1;

        internal static TestSuiteDescriptor Create()
        {
            string? tlsSkip = TlsTestCertificates.PlatformSkipReason;

            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "RPC-with-TLS (RFC 9289)",
                cases: new List<TestCaseDescriptor>
                {
                    Case("ProbeIsAnsweredWithStartTls", "The AUTH_TLS NULL probe is answered with MSG_ACCEPTED SUCCESS and an AUTH_NONE verifier holding STARTTLS (RFC 9289 Section 4.1)", ExecuteProbeAsync, null),
                    Case("ProbeWithoutTlsConfiguredIsNotOffered", "A server without TLS answers the probe without the STARTTLS verifier and keeps serving the connection in cleartext (RFC 9289 Section 4.1)", ExecuteNotOfferedAsync, null),
                    Case("ClientThatRequiresTlsFailsWhenNotOffered", "RpcTlsClient.StartTlsAsync throws RpcTlsNegotiationException when the server does not offer TLS and RequireTls is true, and returns the cleartext stream when it is false", ExecuteClientNotOfferedAsync, null),
                    Case("AuthTlsOnNonNullProcedureGetsBadCred", "AUTH_TLS on a procedure other than NULL gets MSG_DENIED AUTH_ERROR AUTH_BADCRED (RFC 9289 Section 4.1)", ExecuteBadCredOnNonNullAsync, null),
                    Case("MalformedProbeGetsBadCred", "An AUTH_TLS probe whose credential body is not empty gets AUTH_BADCRED (RFC 9289 Section 4.1: the credential body MUST be zero length)", ExecuteMalformedProbeAsync, null),
                    Case("TlsRequiredListenerRefusesCleartext", "A listener that requires TLS answers cleartext calls with AUTH_TOOWEAK, audits the refusal, and leaves other listeners in cleartext", ExecuteRequiredRefusesCleartextAsync, null),
                    Case("TlsSettingsValidate", "RpcTlsServerOptions requires a certificate with a private key and validates HandshakeTimeout; UseTls rejects null options", ExecuteSettingsValidationAsync, null),
                    Case("UpgradeNegotiatesTls13WithSunRpcAlpn", "After STARTTLS the same TCP connection upgrades to TLS 1.3 with ALPN sunrpc and serves RPCs inside the session (RFC 9289 Section 5)", ExecuteUpgradeAsync, tlsSkip),
                    Case("ProbeInsideTlsGetsBadCred", "An AUTH_TLS probe inside an established TLS session gets AUTH_BADCRED (RFC 9289 Section 4.1)", ExecuteProbeInsideTlsAsync, tlsSkip),
                    Case("SpuriousDataAfterProbeDropsConnection", "Data other than a TLS ClientHello after STARTTLS is discarded without response and the connection is closed (RFC 9289 Section 5.1.1)", ExecuteSpuriousDataAsync, tlsSkip),
                    Case("Tls12OnlyClientIsRejected", "A client that offers only TLS 1.2 cannot establish a session (RFC 9289 Section 5: implementations MUST NOT negotiate TLS versions prior to 1.3)", ExecuteTls12RejectedAsync, tlsSkip),
                    Case("ClientWithoutAlpnIsRejected", "A client that does not offer ALPN sunrpc cannot establish a session (RFC 9289 Section 5)", ExecuteNoAlpnRejectedAsync, tlsSkip),
                    Case("OpenNfsClientMountsAndReadsOverTls", "OpenNFS.Client probes, upgrades, mounts, and lists the export over TLS; the file system sees RpcTransportSecurity.Current as TLS 1.3 with ALPN sunrpc", ExecuteClientOverTlsAsync, tlsSkip),
                    Case("CleartextCallsSeeCleartextSecurity", "Calls on a connection that never upgraded see RpcTransportSecurity.Cleartext, and an audit record of kind Cleartext is written once per connection", ExecuteCleartextSecurityAsync, tlsSkip),
                    Case("MutualTlsRequiredRejectsClientWithoutCertificate", "With ClientCertificateMode Required, a client without a certificate fails the handshake and the server audits HandshakeFailed (RFC 9289 Section 5.2.1)", ExecuteMtlsNoCertificateAsync, tlsSkip),
                    Case("MutualTlsRequiredAcceptsTrustedClientCertificate", "With ClientCertificateMode Required, a client with a trusted certificate connects and the current call sees that certificate", ExecuteMtlsTrustedAsync, tlsSkip),
                    Case("MutualTlsClientCertificateReachesCallerContext", "A host sees NfsCallerContext.Transport Tls and the client certificate on NFSv3 and NFSv4.0 calls made by OpenNFS.Client over mutual TLS, and Tcp with no certificate over cleartext", ExecuteCallerContextAsync, tlsSkip),
                    Case("UntrustedClientCertificateIsRejected", "A client certificate from an untrusted authority fails validation even in Optional mode", ExecuteMtlsUntrustedAsync, tlsSkip),
                    Case("HostValidatorDecidesClientCertificate", "The host ClientCertificateValidator callback sees the client certificate and its verdict decides the handshake", ExecuteValidatorAsync, tlsSkip),
                    Case("TlsRequiredListenerServesUpgradedClient", "A listener that requires TLS serves a client that upgraded first", ExecuteRequiredServesTlsAsync, tlsSkip),
                    Case("V41SessionRunsOverTls", "An NFSv4.1 session established with OpenNfsV41ClientSessionOptions.Tls runs EXCHANGE_ID and CREATE_SESSION inside TLS", ExecuteV41OverTlsAsync, tlsSkip),
                    Case("SinglePortListenerUpgradesToTls", "The single NFS port offers RPC-with-TLS and can require it", ExecuteSinglePortTlsAsync, tlsSkip),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute, string? skipReason)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                skip: skipReason is not null,
                skipReason: skipReason,
                executeAsync: execute);
        }

        private static async Task ExecuteProbeAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await connection.CallAsync(CreateNullCall(77, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false);
            RequireAccepted(reply, accept_stat.SUCCESS, "AUTH_TLS probe");
            if (!IsStartTls(reply) || reply.Header.xid != 77)
            {
                throw new InvalidOperationException("The AUTH_TLS probe reply did not carry the STARTTLS verifier for xid 77.");
            }
        }

        private static async Task ExecuteNotOfferedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await connection.CallAsync(CreateNullCall(1, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false);
            if (IsStartTls(reply))
            {
                throw new InvalidOperationException("A server without TLS answered the probe with STARTTLS.");
            }

            RequireAccepted(await connection.CallAsync(CreateNullCall(2, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "cleartext NULL after an unanswered probe");
        }

        private static async Task ExecuteClientNotOfferedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            using (TcpClient client = await ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false))
            {
                bool threw = false;
                try
                {
                    await RpcTlsClient.StartTlsAsync(client.GetStream(), NfsProgram, NfsV3, new RpcTlsClientOptions("localhost"), cancellationToken).ConfigureAwait(false);
                }
                catch (RpcTlsNegotiationException)
                {
                    threw = true;
                }

                if (!threw)
                {
                    throw new InvalidOperationException("StartTlsAsync did not throw RpcTlsNegotiationException when TLS was not offered.");
                }
            }

            using (TcpClient client = await ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false))
            {
                RpcTlsClientConnection result = await RpcTlsClient.StartTlsAsync(
                    client.GetStream(),
                    NfsProgram,
                    NfsV3,
                    new RpcTlsClientOptions("localhost") { RequireTls = false },
                    cancellationToken).ConfigureAwait(false);
                if (result.Security.IsTlsProtected || !ReferenceEquals(result.Stream, client.GetStream()))
                {
                    throw new InvalidOperationException("With RequireTls false the client must keep the cleartext stream.");
                }
            }

            bool requireFalseWorksWithClient = false;
            await using (OpenNfsClient nfs = new OpenNfsClientBuilder()
                .WithServer("127.0.0.1", server.Application.NfsPort)
                .WithTls(new RpcTlsClientOptions("localhost") { RequireTls = false })
                .Build())
            {
                await nfs.ConnectAsync(cancellationToken).ConfigureAwait(false);
                requireFalseWorksWithClient = true;
            }

            if (!requireFalseWorksWithClient)
            {
                throw new InvalidOperationException("OpenNfsClient with RequireTls false did not connect.");
            }
        }

        private static async Task ExecuteBadCredOnNonNullAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(3, NfsProgram, NfsV3, NfsV3GetAttr, credential: CreateAuthTlsCredential(), procedurePayload: new byte[] { 0, 0, 0, 0 });
            RequireAuthError(await connection.CallAsync(call, cancellationToken).ConfigureAwait(false), auth_stat.AUTH_BADCRED, "AUTH_TLS on GETATTR");
        }

        private static async Task ExecuteMalformedProbeAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope call = CreateNullCall(4, NfsProgram, NfsV3, CreateAuthTlsCredential(new byte[] { 1, 2, 3, 4 }));
            RequireAuthError(await connection.CallAsync(call, cancellationToken).ConfigureAwait(false), auth_stat.AUTH_BADCRED, "AUTH_TLS probe with a non-empty body");
        }

        private static async Task ExecuteRequiredRefusesCleartextAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                tls: TlsTestCertificates.CreateServerOptions(),
                requireTlsOn: OpenNfsListeners.NfsV3).ConfigureAwait(false);
            await using (RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false))
            {
                RequireAuthError(await connection.CallAsync(CreateNullCall(1, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false), auth_stat.AUTH_TOOWEAK, "cleartext NULL on a TLS-required listener");
                RpcMessageEnvelope getattr = RpcMessageFactory.CreateCall(2, NfsProgram, NfsV3, NfsV3GetAttr, procedurePayload: new byte[] { 0, 0, 0, 0 });
                RequireAuthError(await connection.CallAsync(getattr, cancellationToken).ConfigureAwait(false), auth_stat.AUTH_TOOWEAK, "cleartext GETATTR on a TLS-required listener");
                RpcMessageEnvelope probe = await connection.CallAsync(CreateNullCall(3, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false);
                if (!IsStartTls(probe))
                {
                    throw new InvalidOperationException("A TLS-required listener must still answer the probe with STARTTLS.");
                }
            }

            if (!server.AuditRecords.Any(static record => record.Outcome == RpcTlsAuditOutcome.CleartextRefused))
            {
                throw new InvalidOperationException("Expected a CleartextRefused audit record.");
            }

            await using RawRpcTestConnection mount = await RawRpcTestConnection.ConnectAsync(server.Application.MountPort, cancellationToken).ConfigureAwait(false);
            RequireAccepted(await mount.CallAsync(CreateNullCall(5, MountProgram, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "cleartext MOUNT NULL on a listener that does not require TLS");
        }

        private static Task ExecuteSettingsValidationAsync(CancellationToken cancellationToken)
        {
            using (X509Certificate2 publicOnly = CreatePublicOnly(TlsTestCertificates.Server))
            {
                ExpectThrows<ArgumentException>(() => new RpcTlsServerOptions(publicOnly), "certificate without a private key");
            }

            ExpectThrows<ArgumentNullException>(() => new RpcTlsServerOptions(null!), "null certificate");
            RpcTlsServerOptions options = new RpcTlsServerOptions(TlsTestCertificates.Server);
            if (options.HandshakeTimeout != RpcTlsServerOptions.DefaultHandshakeTimeout || options.ClientCertificateMode != RpcTlsClientCertificateMode.Optional)
            {
                throw new InvalidOperationException("Unexpected RpcTlsServerOptions defaults.");
            }

            ExpectThrows<ArgumentOutOfRangeException>(() => options.HandshakeTimeout = TimeSpan.FromMilliseconds(10), "handshake timeout below the minimum");
            ExpectThrows<ArgumentOutOfRangeException>(() => options.HandshakeTimeout = TimeSpan.FromHours(1), "handshake timeout above the maximum");
            options.HandshakeTimeout = RpcTlsServerOptions.MinimumHandshakeTimeout;
            options.HandshakeTimeout = RpcTlsServerOptions.MaximumHandshakeTimeout;
            ExpectThrows<ArgumentNullException>(() => new OpenNfsServerBuilder().UseTls(null!), "UseTls(null)");
            ExpectThrows<ArgumentException>(() => new RpcTlsClientOptions(" "), "empty target host");
            if (!new RpcTlsClientOptions("localhost").RequireTls)
            {
                throw new InvalidOperationException("RpcTlsClientOptions.RequireTls must default to true.");
            }

            RpcConnectionInfo legacy = new RpcConnectionInfo(RpcTransportProtocol.Tcp, null, null, isTls: true, clientCertificate: TlsTestCertificates.Client);
            RpcConnectionInfo cleartext = new RpcConnectionInfo(RpcTransportProtocol.Tcp, null, null, RpcTransportSecurity.Cleartext);
            if (!legacy.Security.IsTlsProtected
                || !ReferenceEquals(legacy.Security.ClientCertificate, TlsTestCertificates.Client)
                || cleartext.IsTls
                || cleartext.ClientCertificate is not null
                || !ReferenceEquals(cleartext.Security, RpcTransportSecurity.Cleartext))
            {
                throw new InvalidOperationException("RpcConnectionInfo.Security does not agree with IsTls and ClientCertificate.");
            }

            ExpectThrows<ArgumentNullException>(() => new RpcConnectionInfo(RpcTransportProtocol.Tcp, null, null, (RpcTransportSecurity)null!), "null security");

            if (RpcTransportSecurity.Current.IsTlsProtected || !ReferenceEquals(RpcTransportSecurity.Current, RpcTransportSecurity.Cleartext))
            {
                throw new InvalidOperationException("Outside an RPC call RpcTransportSecurity.Current must be Cleartext.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        private static async Task ExecuteUpgradeAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope probe = await connection.CallAsync(CreateNullCall(1, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false);
            if (!IsStartTls(probe))
            {
                throw new InvalidOperationException("Expected STARTTLS.");
            }

            await connection.UpgradeAsync(TlsTestCertificates.CreateRawClientOptions(), cancellationToken).ConfigureAwait(false);
            SslStream ssl = (SslStream)connection.Stream;
            if (ssl.SslProtocol != SslProtocols.Tls13 || ssl.NegotiatedApplicationProtocol != new SslApplicationProtocol("sunrpc"))
            {
                throw new InvalidOperationException("Expected TLS 1.3 with ALPN sunrpc, got " + ssl.SslProtocol + " / " + ssl.NegotiatedApplicationProtocol + ".");
            }

            RequireAccepted(await connection.CallAsync(CreateNullCall(2, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL inside TLS");
            RpcTlsAuditRecord? established = server.AuditRecords.FirstOrDefault(static record => record.Outcome == RpcTlsAuditOutcome.Established);
            if (established is null || !established.Security.IsTlsProtected || established.Security.Protocol != SslProtocols.Tls13 || established.RemoteEndpoint is null)
            {
                throw new InvalidOperationException("Expected an Established audit record with TLS 1.3 and the peer address (RFC 9289 Section 6.1).");
            }
        }

        private static async Task ExecuteProbeInsideTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await UpgradeRawAsync(server.Application.NfsPort, TlsTestCertificates.CreateRawClientOptions(), cancellationToken).ConfigureAwait(false);
            RequireAuthError(
                await connection.CallAsync(CreateNullCall(9, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false),
                auth_stat.AUTH_BADCRED,
                "AUTH_TLS probe inside TLS");
            RequireAccepted(await connection.CallAsync(CreateNullCall(10, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL inside TLS after the refused probe");
        }

        private static async Task ExecuteSpuriousDataAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope probe = await connection.CallAsync(CreateNullCall(1, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false);
            RequireAccepted(probe, accept_stat.SUCCESS, "cleartext NULL before the probe");
            if (!IsStartTls(await connection.CallAsync(CreateNullCall(2, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false)))
            {
                throw new InvalidOperationException("Expected STARTTLS.");
            }

            await connection.SendAsync(CreateNullCall(3, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false);
            if (!await connection.WaitForPeerCloseWithoutDataAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The server answered or kept the connection open after cleartext data followed STARTTLS.");
            }
        }

        private static async Task ExecuteTls12RejectedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ExpectHandshakeFailureAsync(server, TlsTestCertificates.CreateRawClientOptions(SslProtocols.Tls12), "TLS 1.2 only client", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteNoAlpnRejectedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            SslClientAuthenticationOptions options = TlsTestCertificates.CreateRawClientOptions();
            options.ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11 };
            await ExpectHandshakeFailureAsync(server, options, "client offering ALPN http/1.1", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteClientOverTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            IReadOnlyList<string> names = await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, TlsTestCertificates.CreateClientOptions(), cancellationToken).ConfigureAwait(false);
            if (!names.Contains("hello.txt"))
            {
                throw new InvalidOperationException("READDIR over TLS did not list hello.txt.");
            }

            RpcTransportSecurity observed = server.FileSystem.LastObserved ?? throw new InvalidOperationException("The file system saw no call.");
            if (!observed.IsTlsProtected
                || observed.Protocol != SslProtocols.Tls13
                || observed.ApplicationProtocol != RpcTlsServerOptions.ApplicationProtocolName
                || observed.CipherSuite is null
                || observed.ServerCertificate is null
                || observed.ClientCertificate is not null)
            {
                throw new InvalidOperationException("Unexpected transport security inside the call: " + observed + ".");
            }

            if (server.FileSystem.Observed.Any(static security => !security.IsTlsProtected))
            {
                throw new InvalidOperationException("A call of the TLS client was seen as cleartext.");
            }
        }

        private static async Task ExecuteCleartextSecurityAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, null, cancellationToken).ConfigureAwait(false);
            RpcTransportSecurity observed = server.FileSystem.LastObserved ?? throw new InvalidOperationException("The file system saw no call.");
            if (observed.IsTlsProtected || observed.ClientCertificate is not null)
            {
                throw new InvalidOperationException("A cleartext call was seen as TLS protected.");
            }

            if (!server.AuditRecords.Any(static record => record.Outcome == RpcTlsAuditOutcome.Cleartext))
            {
                throw new InvalidOperationException("Expected a Cleartext audit record for the cleartext connection.");
            }
        }

        private static async Task ExecuteMtlsNoCertificateAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required)).ConfigureAwait(false);
            await ExpectClientFailureAsync(server, TlsTestCertificates.CreateClientOptions(), "client without a certificate", cancellationToken).ConfigureAwait(false);
            await WaitForAuditAsync(server, RpcTlsAuditOutcome.HandshakeFailed, cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteMtlsTrustedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required)).ConfigureAwait(false);
            await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client), cancellationToken).ConfigureAwait(false);
            RpcTransportSecurity observed = server.FileSystem.LastObserved ?? throw new InvalidOperationException("The file system saw no call.");
            if (!observed.IsClientAuthenticated || observed.ClientCertificate is null || observed.ClientCertificate.Thumbprint != TlsTestCertificates.Client.Thumbprint)
            {
                throw new InvalidOperationException("The current call did not expose the client certificate: " + observed + ".");
            }
        }

        private static async Task ExecuteCallerContextAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            RpcTlsClientOptions tls = TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client);
            await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, tls, cancellationToken).ConfigureAwait(false);
            await using (OpenNfsClient v40 = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.Nfs40Port).WithTls(tls).Build())
            {
                await v40.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV40LookupResult root = await v40.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
                OpenNfsV40LookupResult file = await v40.Directories.LookupV40Async(root.ObjectFileHandle.ToArray(), "hello.txt", cancellationToken).ConfigureAwait(false);
                if (!file.IsSuccess)
                {
                    throw new InvalidOperationException("NFSv4.0 LOOKUP over mutual TLS failed.");
                }
            }

            foreach (int version in new[] { 3, 4 })
            {
                NfsCallerContext[] callers = server.FileSystem.Callers.Where(caller => caller.ProtocolVersion == version).ToArray();
                if (callers.Length == 0)
                {
                    throw new InvalidOperationException("The file system saw no caller context for NFS version " + version + ".");
                }

                foreach (NfsCallerContext caller in callers)
                {
                    if (caller.Transport != NfsTransportKind.Tls
                        || caller.ClientCertificate is null
                        || caller.ClientCertificate.Thumbprint != TlsTestCertificates.Client.Thumbprint
                        || (version == 4 && caller.MinorVersion != 0))
                    {
                        throw new InvalidOperationException(
                            "NFS version " + version + " caller context: transport " + caller.Transport + ", certificate "
                            + (caller.ClientCertificate?.Subject ?? "(none)") + ", minor version " + caller.MinorVersion + ".");
                    }
                }
            }

            while (server.FileSystem.Callers.TryDequeue(out _))
            {
            }

            await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, null, cancellationToken).ConfigureAwait(false);
            if (server.FileSystem.Callers.IsEmpty
                || server.FileSystem.Callers.Any(static caller => caller.Transport != NfsTransportKind.Tcp || caller.ClientCertificate is not null))
            {
                throw new InvalidOperationException("Cleartext calls must report NfsTransportKind.Tcp and no client certificate.");
            }
        }

        private static async Task ExecuteMtlsUntrustedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ExpectClientFailureAsync(server, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.UntrustedClient), "untrusted client certificate", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteValidatorAsync(CancellationToken cancellationToken)
        {
            List<string> seen = new List<string>();
            RpcTlsServerOptions options = TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required);
            options.ClientCertificateValidator = context =>
            {
                lock (seen)
                {
                    seen.Add(context.Certificate.Subject);
                }

                return context.Certificate.Subject.Contains("opennfs-untrusted-client", StringComparison.Ordinal);
            };

            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: options).ConfigureAwait(false);

            // The validator overrides chain trust in both directions: it accepts the certificate from the unrelated authority
            // and rejects the one the configured trust anchor would accept.
            await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.UntrustedClient), cancellationToken).ConfigureAwait(false);
            await ExpectClientFailureAsync(server, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client), "certificate the validator rejects", cancellationToken).ConfigureAwait(false);
            lock (seen)
            {
                if (!seen.Any(static subject => subject.Contains("opennfs-test-client", StringComparison.Ordinal))
                    || !seen.Any(static subject => subject.Contains("opennfs-untrusted-client", StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException("The validator did not see both client certificates: " + string.Join("; ", seen));
                }
            }
        }

        private static async Task ExecuteRequiredServesTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                tls: TlsTestCertificates.CreateServerOptions(),
                requireTlsOn: OpenNfsListeners.NfsV3 | OpenNfsListeners.Mount).ConfigureAwait(false);
            IReadOnlyList<string> names = await MountAndListV3Async(server.Application.MountPort, server.Application.NfsPort, TlsTestCertificates.CreateClientOptions(), cancellationToken).ConfigureAwait(false);
            if (!names.Contains("hello.txt"))
            {
                throw new InvalidOperationException("READDIR on a TLS-required listener did not list hello.txt.");
            }
        }

        private static async Task ExecuteV41OverTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                enable41: true,
                tls: TlsTestCertificates.CreateServerOptions(),
                requireTlsOn: OpenNfsListeners.Nfs41).ConfigureAwait(false);
            await using OpenNfsV41ClientSession session = await ServerIdentitySuites.EstablishV41Async(server.Application.Nfs41Port, cancellationToken, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client)).ConfigureAwait(false);
            if (!session.TransportSecurity.IsTlsProtected || session.TransportSecurity.Protocol != SslProtocols.Tls13 || session.SessionId.Count != 16)
            {
                throw new InvalidOperationException("The NFSv4.1 session did not run over TLS 1.3.");
            }
        }

        private static async Task ExecuteSinglePortTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                singlePort: true,
                tls: TlsTestCertificates.CreateServerOptions(),
                requireTlsOn: OpenNfsListeners.SingleNfsPort).ConfigureAwait(false);
            int port = server.Application.SingleNfsPort;
            await using (RawRpcTestConnection cleartext = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false))
            {
                RequireAuthError(await cleartext.CallAsync(CreateNullCall(1, NfsProgram, 4), cancellationToken).ConfigureAwait(false), auth_stat.AUTH_TOOWEAK, "cleartext NULL v4 on the TLS-required single port");
            }

            IReadOnlyList<string> names = await MountAndListV3Async(server.Application.MountPort, port, TlsTestCertificates.CreateClientOptions(), cancellationToken).ConfigureAwait(false);
            if (!names.Contains("hello.txt"))
            {
                throw new InvalidOperationException("READDIR over TLS on the single port did not list hello.txt.");
            }

            await using OpenNfsClient v40 = new OpenNfsClientBuilder().WithServer("127.0.0.1", port).WithTls(TlsTestCertificates.CreateClientOptions()).Build();
            await v40.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsV40LookupResult root = await v40.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
            if (!root.IsSuccess)
            {
                throw new InvalidOperationException("NFSv4.0 PUTROOTFH over TLS on the single port failed.");
            }
        }

        private static async Task<RawRpcTestConnection> UpgradeRawAsync(int port, SslClientAuthenticationOptions options, CancellationToken cancellationToken)
        {
            RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            try
            {
                if (!IsStartTls(await connection.CallAsync(CreateNullCall(1, NfsProgram, NfsV3, CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false)))
                {
                    throw new InvalidOperationException("Expected STARTTLS.");
                }

                await connection.UpgradeAsync(options, cancellationToken).ConfigureAwait(false);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static async Task ExpectHandshakeFailureAsync(TransportTestServer server, SslClientAuthenticationOptions options, string subject, CancellationToken cancellationToken)
        {
            RawRpcTestConnection? connection = null;
            try
            {
                connection = await UpgradeRawAsync(server.Application.NfsPort, options, cancellationToken).ConfigureAwait(false);

                // TLS 1.3 clients finish before the server checks the client side, so a rejection can surface on first use.
                await connection.CallAsync(CreateNullCall(2, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is AuthenticationException || exception is IOException || exception is EndOfStreamException || exception is InvalidDataException)
            {
                return;
            }
            finally
            {
                if (connection is not null)
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException("The " + subject + " established a working session.");
        }

        private static async Task ExpectClientFailureAsync(TransportTestServer server, RpcTlsClientOptions options, string subject, CancellationToken cancellationToken)
        {
            using TcpClient client = await ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            try
            {
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(client.GetStream(), NfsProgram, NfsV3, options, cancellationToken).ConfigureAwait(false);
                RpcTcpTransport transport = new RpcTcpTransport(connection.Stream, new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10))));
                await transport.SendAsync(CreateNullCall(2, NfsProgram, NfsV3), cancellationToken).ConfigureAwait(false);
                await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is RpcTlsNegotiationException || exception is AuthenticationException || exception is IOException || exception is EndOfStreamException || exception is InvalidDataException)
            {
                return;
            }

            throw new InvalidOperationException("The " + subject + " established a working session.");
        }

        private static async Task WaitForAuditAsync(TransportTestServer server, RpcTlsAuditOutcome outcome, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (server.AuditRecords.Any(record => record.Outcome == outcome))
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException("Expected an audit record with outcome " + outcome + ".");
        }

        private static async Task<TcpClient> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static X509Certificate2 CreatePublicOnly(X509Certificate2 certificate)
        {
#if NET9_0_OR_GREATER
            return X509CertificateLoader.LoadCertificate(certificate.RawData);
#else
            return new X509Certificate2(certificate.RawData);
#endif
        }

        private static void ExpectThrows<TException>(Action action, string subject)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException("Expected " + typeof(TException).Name + " for " + subject + ".");
        }
    }
}
