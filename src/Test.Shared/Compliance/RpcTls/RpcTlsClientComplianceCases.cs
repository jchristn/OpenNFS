namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Client-side RPC-with-TLS (RFC 9289) cases for RpcTlsClient and OpenNfsClient. Cases that complete a TLS
    /// handshake skip where the platform cannot run TLS 1.3 (<see cref="TlsTestCertificates.PlatformSkipReason"/>).
    /// </summary>
    internal static class RpcTlsClientComplianceCases
    {
        private const uint NfsProgram = 100003;
        private const uint NfsVersion = 3;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcTls;
            string? tlsSkip = TlsTestCertificates.PlatformSkipReason;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(p, "ClientProbeIsWellFormedAndHonorsNotOffered",
                    "The client probe is NULL with AUTH_TLS, a zero-length credential and an empty AUTH_NONE verifier; without STARTTLS the client sends no ClientHello, fails when TLS is required and continues in cleartext when it is not (RFC 9289 4.1, 6.1.1)",
                    new[] { "AUTH_TLS_PROBE", "PROBE_CREDENTIAL_LENGTH", "PROBE_NOT_OFFERED", "TLS_REQUIRED_POLICY" }, ProbeAsync),
                ComplianceCases.Client(p, "ClientUpgradesTheProbedConnectionToTls13Sunrpc",
                    "RpcTlsClient and OpenNfsClient probe the port they use, upgrade that connection to TLS 1.3 with ALPN sunrpc, and make calls inside it (RFC 9289 4.1, 5)",
                    new[] { "SAME_PORTS", "AUTH_TLS_PROBE", "TLS13_ONLY", "ALPN_SUNRPC" }, UpgradeAsync, skipReason: tlsSkip),
                ComplianceCases.Client(p, "ClientRefusesTls12AndMissingAlpn",
                    "The client establishes no session with a server that offers only TLS 1.2 or selects no ALPN identifier (RFC 9289 5)",
                    new[] { "TLS13_ONLY", "ALPN_SUNRPC" }, RefusalsAsync, skipReason: tlsSkip),
                ComplianceCases.Client(p, "ClientValidatesTheServerCertificate",
                    "The client refuses a server certificate whose subjectAltName does not match the target host and one that does not chain to a trusted anchor (RFC 9289 5.2.1)",
                    new[] { "SERVER_CERTIFICATE_VALIDATION" }, ServerCertificateAsync, skipReason: tlsSkip),
                ComplianceCases.Client(p, "ClientPresentsItsCertificateForMutualAuthentication",
                    "A client configured with a certificate presents it when the server requests one, and a Required-mode server accepts it (RFC 9289 4.2, 5.2.1)",
                    new[] { "PEER_IDENTITY_REQUEST", "MUTUAL_AUTHENTICATION" }, ClientCertificateAsync, skipReason: tlsSkip),
            };
        }

        private static async Task ProbeAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(static call => RpcMessageCodec.Encode(RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS)));
            using (TcpClient required = new TcpClient())
            {
                await required.ConnectAsync("127.0.0.1", peer.Port, cancellationToken).ConfigureAwait(false);
                bool threw = false;
                try
                {
                    await RpcTlsClient.StartTlsAsync(required.GetStream(), NfsProgram, NfsVersion, new RpcTlsClientOptions("localhost"), cancellationToken).ConfigureAwait(false);
                }
                catch (RpcTlsNegotiationException)
                {
                    threw = true;
                }

                Require(threw, "RequireTls did not fail when the server answered without STARTTLS");
            }

            using (TcpClient optional = new TcpClient())
            {
                await optional.ConnectAsync("127.0.0.1", peer.Port, cancellationToken).ConfigureAwait(false);
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(optional.GetStream(), NfsProgram, NfsVersion, new RpcTlsClientOptions("localhost") { RequireTls = false }, cancellationToken).ConfigureAwait(false);
                Require(!connection.Security.IsTlsProtected, "a connection without STARTTLS reports TLS");

                // The next record is an RPC call the peer can decode, so no ClientHello was sent.
                RpcTcpTransport transport = new RpcTcpTransport(connection.Stream);
                await transport.SendAsync(TransportSuiteSupport.CreateNullCall(0x434C0001, NfsProgram, NfsVersion), cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope reply = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                Require(reply.Header.xid == 0x434C0001, "the cleartext call after the unanswered probe was not answered");
            }

            IReadOnlyList<RpcMessageEnvelope> calls = peer.Calls;
            RpcMessageEnvelope[] probes = calls.Where(static call => call.Header.body?.cbody?.cred?.flavor == auth_flavor.AUTH_TLS).ToArray();
            Require(probes.Length == 2, "the peer saw " + probes.Length + " AUTH_TLS probes, expected 2");
            foreach (RpcMessageEnvelope probe in probes)
            {
                call_body body = probe.Header.body!.cbody!;
                Require(body.rpcvers == 2 && body.prog == NfsProgram && body.vers == NfsVersion && body.proc == 0, "the probe is not a NULL call for the program in use");
                Require((body.cred!.body?.Length ?? 0) == 0, "the probe credential is " + body.cred.body!.Length + " bytes, not zero");
                Require(body.verf?.flavor == auth_flavor.AUTH_NONE && (body.verf.body?.Length ?? 0) == 0, "the probe verifier is not an empty AUTH_NONE verifier");
                Require(probe.ProcedurePayload.Length == 0, "the probe carries arguments");
            }
        }

        private static async Task UpgradeAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            using (TcpClient client = new TcpClient())
            {
                await client.ConnectAsync("127.0.0.1", server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(client.GetStream(), NfsProgram, NfsVersion, TlsTestCertificates.CreateClientOptions(), cancellationToken).ConfigureAwait(false);
                Require(connection.Security.IsTlsProtected && connection.Security.Protocol == SslProtocols.Tls13 && connection.Security.ApplicationProtocol == "sunrpc", "RpcTlsClient negotiated " + connection.Security.Protocol + " / " + connection.Security.ApplicationProtocol);
                RpcTcpTransport transport = new RpcTcpTransport(connection.Stream);
                await transport.SendAsync(TransportSuiteSupport.CreateNullCall(0x434C0002, NfsProgram, NfsVersion), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL inside the RpcTlsClient session");
            }

            await using (OpenNfsClient nfs = new OpenNfsClientBuilder()
                .WithServer("127.0.0.1", server.Application.NfsPort)
                .WithMountPort(server.Application.MountPort)
                .WithTls(TlsTestCertificates.CreateClientOptions())
                .Build())
            {
                await nfs.OpenAsync(cancellationToken).ConfigureAwait(false);
                await nfs.Administration.PingNfsV3Async(cancellationToken).ConfigureAwait(false);
                await nfs.Administration.PingMountV3Async(cancellationToken).ConfigureAwait(false);
            }

            Require(server.AuditRecords.Count(static record => record.Outcome == RpcTlsAuditOutcome.Established) >= 3, "the server did not audit an Established session per probed connection");
            Require(!server.AuditRecords.Any(static record => record.Outcome == RpcTlsAuditOutcome.Cleartext), "a client connection stayed in cleartext");
        }

        private static async Task RefusalsAsync(CancellationToken cancellationToken)
        {
            SslServerAuthenticationOptions tls12 = new SslServerAuthenticationOptions
            {
                ServerCertificate = TlsTestCertificates.Server,
                EnabledSslProtocols = SslProtocols.Tls12,
                ApplicationProtocols = new List<SslApplicationProtocol> { new SslApplicationProtocol("sunrpc") },
            };
            await ExpectClientFailureAsync(tls12, TlsTestCertificates.CreateClientOptions(), "a TLS 1.2 server", cancellationToken).ConfigureAwait(false);
            SslServerAuthenticationOptions noAlpn = new SslServerAuthenticationOptions
            {
                ServerCertificate = TlsTestCertificates.Server,
                EnabledSslProtocols = SslProtocols.Tls13,
            };
            await ExpectClientFailureAsync(noAlpn, TlsTestCertificates.CreateClientOptions(), "a server that selects no ALPN identifier", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ServerCertificateAsync(CancellationToken cancellationToken)
        {
            SslServerAuthenticationOptions options = new SslServerAuthenticationOptions
            {
                ServerCertificate = TlsTestCertificates.Server,
                EnabledSslProtocols = SslProtocols.Tls13,
                ApplicationProtocols = new List<SslApplicationProtocol> { new SslApplicationProtocol("sunrpc") },
            };
            RpcTlsClientOptions wrongHost = new RpcTlsClientOptions("wrong-host.compliance.test")
            {
                ServerCertificateChainPolicy = TlsTestCertificates.CreateTrustPolicy(),
                HandshakeTimeout = TimeSpan.FromSeconds(10),
            };
            await ExpectClientFailureAsync(options, wrongHost, "a server certificate for another host", cancellationToken).ConfigureAwait(false);
            RpcTlsClientOptions systemTrust = new RpcTlsClientOptions("localhost") { HandshakeTimeout = TimeSpan.FromSeconds(10) };
            await ExpectClientFailureAsync(options, systemTrust, "a server certificate from an authority the client does not trust", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExpectClientFailureAsync(SslServerAuthenticationOptions serverOptions, RpcTlsClientOptions clientOptions, string subject, CancellationToken cancellationToken)
        {
            await using RpcTlsComplianceRawServer server = RpcTlsComplianceRawServer.Start(serverOptions);
            using TcpClient client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", server.Port, cancellationToken).ConfigureAwait(false);
            try
            {
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(client.GetStream(), NfsProgram, NfsVersion, clientOptions, cancellationToken).ConfigureAwait(false);
                RpcTcpTransport transport = new RpcTcpTransport(connection.Stream);
                await transport.SendAsync(TransportSuiteSupport.CreateNullCall(0x434C0003, NfsProgram, NfsVersion), cancellationToken).ConfigureAwait(false);
                await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is RpcTlsNegotiationException || exception is AuthenticationException || exception is IOException || exception is EndOfStreamException || exception is InvalidDataException)
            {
                return;
            }

            throw new InvalidOperationException("The client established a working session with " + subject + ".");
        }

        private static async Task ClientCertificateAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, tls: TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required)).ConfigureAwait(false);
            using (TcpClient client = new TcpClient())
            {
                await client.ConnectAsync("127.0.0.1", server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
                RpcTlsClientConnection connection = await RpcTlsClient.StartTlsAsync(client.GetStream(), NfsProgram, NfsVersion, TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client), cancellationToken).ConfigureAwait(false);
                RpcTcpTransport transport = new RpcTcpTransport(connection.Stream);
                await transport.SendAsync(TransportSuiteSupport.CreateNullCall(0x434C0004, NfsProgram, NfsVersion), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL over mutual TLS");
            }

            X509Certificate2? presented = server.AuditRecords.FirstOrDefault(static record => record.Outcome == RpcTlsAuditOutcome.Established)?.Security.ClientCertificate;
            Require(presented is not null && presented.Thumbprint == TlsTestCertificates.Client.Thumbprint, "the server did not see the client certificate");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message + ".");
            }
        }
    }
}
