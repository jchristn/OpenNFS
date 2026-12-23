namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net.Security;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Server-side RPC-with-TLS (RFC 9289) cases on every listener. Cases that complete a TLS handshake skip where the
    /// platform cannot run a TLS 1.3 server and client (<see cref="TlsTestCertificates.PlatformSkipReason"/>).
    /// </summary>
    internal static class RpcTlsServerComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcTls;
            string? tlsSkip = TlsTestCertificates.PlatformSkipReason;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "ProbeOnEveryListenerGetsStartTls",
                    "The AUTH_TLS NULL probe on every listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, 4.1, 4.2) gets MSG_ACCEPTED SUCCESS with the call's xid, void results and an AUTH_NONE verifier holding the 8 bytes STARTTLS (RFC 9289 4.1)",
                    new[] { "AUTH_TLS_PROBE", "SAME_PORTS" }, ProbeEveryListenerAsync),
                ComplianceCases.Server(p, "ProbeWithoutTlsIsNotOfferedOnEveryListener",
                    "Without TLS configured, every listener answers the probe without STARTTLS and keeps serving cleartext on the connection (RFC 9289 4.1)",
                    new[] { "PROBE_NOT_OFFERED" }, NotOfferedAsync),
                ComplianceCases.Server(p, "AuthTlsOnNonNullProcedureGetsBadCredOnEveryListener",
                    "AUTH_TLS on a procedure other than NULL gets MSG_DENIED AUTH_ERROR AUTH_BADCRED on every listener (RFC 9289 4.1)",
                    new[] { "AUTH_TLS_NON_NULL" }, NonNullAsync, errors: new[] { "AUTH_TLS_NON_NULL:AUTH_BADCRED" }),
                ComplianceCases.Server(p, "NonEmptyProbeCredentialGetsBadCred",
                    "An AUTH_TLS probe with a non-empty credential body gets AUTH_BADCRED on every listener (RFC 9289 4.1)",
                    new[] { "PROBE_CREDENTIAL_LENGTH" }, NonEmptyCredentialAsync, errors: new[] { "PROBE_CREDENTIAL_LENGTH:AUTH_BADCRED" }),
                ComplianceCases.Server(p, "TlsRequiredListenerRefusesCleartextButAnswersProbe",
                    "A listener that requires TLS answers cleartext NULL and other calls with AUTH_ERROR AUTH_TOOWEAK, still answers the probe with STARTTLS, audits CleartextRefused, and other listeners stay in cleartext (RFC 9289 6.1.1, 6.4)",
                    new[] { "TLS_REQUIRED_POLICY", "AUDIT_LOG" }, RequiredPolicyAsync),
                ComplianceCases.Server(p, "CleartextSelectionIsAudited",
                    "A connection that never upgrades is audited once as Cleartext with the listener and peer (RFC 9289 6.1)",
                    new[] { "AUDIT_LOG" }, CleartextAuditAsync),
                ComplianceCases.Server(p, "UpgradeOnEveryListenerNegotiatesTls13AndSunrpc",
                    "After STARTTLS every listener upgrades the same connection to TLS 1.3 with ALPN sunrpc, serves NULL inside the session, and audits Established with the peer (RFC 9289 4.1, 5, 6.1)",
                    new[] { "SAME_PORTS", "AUTH_TLS_PROBE", "TLS13_ONLY", "ALPN_SUNRPC", "AUDIT_LOG" }, UpgradeEveryListenerAsync, skipReason: tlsSkip),
                ComplianceCases.Server(p, "ProbeInsideTlsGetsBadCred",
                    "An AUTH_TLS probe inside an established session gets AUTH_BADCRED and the session keeps serving (RFC 9289 4.1)",
                    new[] { "PROBE_INSIDE_TLS" }, ProbeInsideTlsAsync, errors: new[] { "PROBE_INSIDE_TLS:AUTH_BADCRED" }, skipReason: tlsSkip),
                ComplianceCases.Server(p, "Tls12AndMissingAlpnAreRefused",
                    "A client offering only TLS 1.2, and a client offering only ALPN http/1.1, cannot establish a session (RFC 9289 5)",
                    new[] { "TLS13_ONLY", "ALPN_SUNRPC" }, RefusedHandshakesAsync, skipReason: tlsSkip),
                ComplianceCases.Server(p, "SpuriousDataAfterStartTlsDropsConnection",
                    "Cleartext RPC data after STARTTLS is discarded without response and the connection is dropped (RFC 9289 5.1.1)",
                    new[] { "SPURIOUS_DATA" }, SpuriousDataAsync, skipReason: tlsSkip),
                ComplianceCases.Server(p, "ServerRequestsClientCertificate",
                    "In Optional mode the server requests a client certificate, so one the client holds reaches the audit record and the call (RFC 9289 4.2)",
                    new[] { "PEER_IDENTITY_REQUEST" }, PeerIdentityAsync, skipReason: tlsSkip),
                ComplianceCases.Server(p, "ClientCertificatesAreValidated",
                    "An untrusted client certificate is refused in Optional mode, a client without one is refused in Required mode, and a trusted one is accepted in Required mode (RFC 9289 4.2, 5.2.1)",
                    new[] { "MUTUAL_AUTHENTICATION" }, MutualAuthenticationAsync, skipReason: tlsSkip),
                ComplianceCases.Server(p, "RpcSecGssInsideTlsRunsWithoutChannelBinding",
                    "An RPCSEC_GSS context is created and used inside an RPC-with-TLS session with no tls-exporter channel binding, which RFC 9289 4.2.1 requires; this documents the gap",
                    new[] { "GSS_CHANNEL_BINDING" }, GssInsideTlsAsync, skipReason: tlsSkip),
            };
        }

        private static Task<TransportTestServer> StartAsync(CancellationToken cancellationToken, RpcTlsServerOptions? tls, OpenNfsListeners requireTlsOn = OpenNfsListeners.None)
        {
            return TransportTestServer.StartAsync(cancellationToken, enable41: true, enable42: true, tls: tls, requireTlsOn: requireTlsOn);
        }

        private static async Task ForEveryListenerAsync(TransportTestServer server, Func<RpcComplianceListener, int, Task> body)
        {
            List<string> failures = new List<string>();
            foreach (RpcComplianceListener listener in RpcComplianceListener.All)
            {
                try
                {
                    await body(listener, listener.Port(server)).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add(listener.Name + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }

        private static RpcMessageEnvelope Probe(uint xid, RpcComplianceListener listener, byte[]? body = null)
        {
            return TransportSuiteSupport.CreateNullCall(xid, listener.Program, listener.Version, TransportSuiteSupport.CreateAuthTlsCredential(body));
        }

        private static void RequireStartTls(RpcMessageEnvelope reply, uint xid, string subject)
        {
            RpcComplianceWire.RequireReplyTo(reply, xid, subject);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.SUCCESS, subject);
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            Require(verifier?.flavor == auth_flavor.AUTH_NONE && verifier.body is not null && verifier.body.Length == 8 && Encoding.ASCII.GetString(verifier.body) == "STARTTLS", subject + ": the verifier is not AUTH_NONE with the 8 bytes STARTTLS");
            RpcComplianceWire.RequireEmptyPayload(reply, subject);
        }

        private static async Task ProbeEveryListenerAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                RequireStartTls(await connection.CallAsync(Probe(0x544C5301, listener), cancellationToken).ConfigureAwait(false), 0x544C5301, "probe");
            }).ConfigureAwait(false);
        }

        private static async Task NotOfferedAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, null).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope reply = await connection.CallAsync(Probe(2, listener), cancellationToken).ConfigureAwait(false);
                Require(!TransportSuiteSupport.IsStartTls(reply), "a server without TLS answered STARTTLS");
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(3, listener.Program, listener.Version), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "cleartext NULL after the probe");
            }).ConfigureAwait(false);
        }

        private static async Task NonNullAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope call = RpcMessageFactory.CreateCall(4, listener.Program, listener.Version, listener.ArgumentProcedure, credential: TransportSuiteSupport.CreateAuthTlsCredential(), procedurePayload: new byte[4]);
                RpcComplianceWire.RequireAuthError(await connection.CallAsync(call, cancellationToken).ConfigureAwait(false), "AUTH_TLS on procedure " + listener.ArgumentProcedure, auth_stat.AUTH_BADCRED);
            }).ConfigureAwait(false);
        }

        private static async Task NonEmptyCredentialAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireAuthError(await connection.CallAsync(Probe(5, listener, new byte[] { 1, 2, 3, 4 }), cancellationToken).ConfigureAwait(false), "probe with a 4-byte credential", auth_stat.AUTH_BADCRED);
            }).ConfigureAwait(false);
        }

        private static async Task RequiredPolicyAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions(), OpenNfsListeners.NfsV3).ConfigureAwait(false);
            await using (RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false))
            {
                RpcComplianceWire.RequireAuthError(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(6, 100003, 3), cancellationToken).ConfigureAwait(false), "cleartext NULL", auth_stat.AUTH_TOOWEAK);
                RpcMessageEnvelope getattr = RpcMessageFactory.CreateCall(7, 100003, 3, 1, procedurePayload: new byte[4]);
                RpcComplianceWire.RequireAuthError(await connection.CallAsync(getattr, cancellationToken).ConfigureAwait(false), "cleartext GETATTR", auth_stat.AUTH_TOOWEAK);
                RequireStartTls(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(8, 100003, 3, TransportSuiteSupport.CreateAuthTlsCredential()), cancellationToken).ConfigureAwait(false), 8, "probe on the TLS-required listener");
            }

            Require(server.AuditRecords.Any(static record => record.Outcome == RpcTlsAuditOutcome.CleartextRefused && record.RemoteEndpoint is not null), "no CleartextRefused audit record with the peer");
            await using RawRpcTestConnection mount = await RawRpcTestConnection.ConnectAsync(server.Application.MountPort, cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(await mount.CallAsync(TransportSuiteSupport.CreateNullCall(9, 100005, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "cleartext MOUNT NULL");
        }

        private static async Task CleartextAuditAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await using (RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.NfsPort, cancellationToken).ConfigureAwait(false))
            {
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(10, 100003, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "cleartext NULL");
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(11, 100003, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "second cleartext NULL");
            }

            RpcTlsAuditRecord[] cleartext = server.AuditRecords.Where(static record => record.Outcome == RpcTlsAuditOutcome.Cleartext).ToArray();
            Require(cleartext.Length == 1 && !cleartext[0].Security.IsTlsProtected && cleartext[0].RemoteEndpoint is not null && !string.IsNullOrEmpty(cleartext[0].Listener), "expected one Cleartext audit record with the listener and peer, saw " + cleartext.Length);
        }

        private static async Task<RawRpcTestConnection> UpgradeAsync(int port, RpcComplianceListener listener, SslClientAuthenticationOptions options, CancellationToken cancellationToken)
        {
            RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            try
            {
                RequireStartTls(await connection.CallAsync(Probe(12, listener), cancellationToken).ConfigureAwait(false), 12, "probe");
                await connection.UpgradeAsync(options, cancellationToken).ConfigureAwait(false);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static async Task UpgradeEveryListenerAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await UpgradeAsync(port, listener, TlsTestCertificates.CreateRawClientOptions(), cancellationToken).ConfigureAwait(false);
                SslStream ssl = (SslStream)connection.Stream;
                Require(ssl.SslProtocol == SslProtocols.Tls13 && ssl.NegotiatedApplicationProtocol == new SslApplicationProtocol("sunrpc"), "negotiated " + ssl.SslProtocol + " / " + ssl.NegotiatedApplicationProtocol);
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(13, listener.Program, listener.Version), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL inside TLS");
            }).ConfigureAwait(false);
            int established = server.AuditRecords.Count(static record => record.Outcome == RpcTlsAuditOutcome.Established && record.Security.IsTlsProtected && record.Security.Protocol == SslProtocols.Tls13 && record.RemoteEndpoint is not null);
            Require(established == RpcComplianceListener.All.Count, "expected " + RpcComplianceListener.All.Count + " Established audit records with TLS 1.3 and the peer, saw " + established);
        }

        private static async Task ProbeInsideTlsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await UpgradeAsync(port, listener, TlsTestCertificates.CreateRawClientOptions(), cancellationToken).ConfigureAwait(false);
                RpcComplianceWire.RequireAuthError(await connection.CallAsync(Probe(14, listener), cancellationToken).ConfigureAwait(false), "probe inside TLS", auth_stat.AUTH_BADCRED);
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(15, listener.Program, listener.Version), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL after the refused probe");
            }).ConfigureAwait(false);
        }

        private static async Task RefusedHandshakesAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            RpcComplianceListener nfs = RpcComplianceListener.All.First(static listener => listener.Name == "NFSv3");
            await ExpectRefusedAsync(server, nfs, TlsTestCertificates.CreateRawClientOptions(SslProtocols.Tls12), "TLS 1.2 only client", cancellationToken).ConfigureAwait(false);
            SslClientAuthenticationOptions http = TlsTestCertificates.CreateRawClientOptions();
            http.ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11 };
            await ExpectRefusedAsync(server, nfs, http, "client offering only ALPN http/1.1", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExpectRefusedAsync(TransportTestServer server, RpcComplianceListener listener, SslClientAuthenticationOptions options, string subject, CancellationToken cancellationToken)
        {
            RawRpcTestConnection? connection = null;
            try
            {
                connection = await UpgradeAsync(listener.Port(server), listener, options, cancellationToken).ConfigureAwait(false);

                // A TLS 1.3 client finishes before the server has checked it, so a refusal can surface on first use.
                await connection.CallAsync(TransportSuiteSupport.CreateNullCall(16, listener.Program, listener.Version), cancellationToken).ConfigureAwait(false);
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

        private static async Task SpuriousDataAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            await ForEveryListenerAsync(server, async (listener, port) =>
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                RequireStartTls(await connection.CallAsync(Probe(17, listener), cancellationToken).ConfigureAwait(false), 17, "probe");
                await connection.SendAsync(TransportSuiteSupport.CreateNullCall(18, listener.Program, listener.Version), cancellationToken).ConfigureAwait(false);
                Require(await connection.WaitForPeerCloseWithoutDataAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false), "the server answered or kept the connection after cleartext data followed STARTTLS");
            }).ConfigureAwait(false);
        }

        private static async Task PeerIdentityAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            RpcComplianceListener nfs = RpcComplianceListener.All.First(static listener => listener.Name == "NFSv3");
            await using (RawRpcTestConnection connection = await UpgradeAsync(server.Application.NfsPort, nfs, TlsTestCertificates.CreateRawClientOptions(clientCertificate: TlsTestCertificates.Client), cancellationToken).ConfigureAwait(false))
            {
                TransportSuiteSupport.RequireAccepted(await connection.CallAsync(TransportSuiteSupport.CreateNullCall(19, 100003, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL with a client certificate");
            }

            RpcTlsAuditRecord? established = server.AuditRecords.FirstOrDefault(static record => record.Outcome == RpcTlsAuditOutcome.Established);
            X509Certificate2? presented = established?.Security.ClientCertificate;
            Require(presented is not null && presented.Thumbprint == TlsTestCertificates.Client.Thumbprint, "the server did not receive the client certificate, so it did not request one");
        }

        private static async Task MutualAuthenticationAsync(CancellationToken cancellationToken)
        {
            RpcComplianceListener nfs = RpcComplianceListener.All.First(static listener => listener.Name == "NFSv3");
            await using (TransportTestServer optional = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false))
            {
                await ExpectRefusedAsync(optional, nfs, TlsTestCertificates.CreateRawClientOptions(clientCertificate: TlsTestCertificates.UntrustedClient), "client with an untrusted certificate", cancellationToken).ConfigureAwait(false);
            }

            await using TransportTestServer required = await StartAsync(cancellationToken, TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required)).ConfigureAwait(false);
            await ExpectRefusedAsync(required, nfs, TlsTestCertificates.CreateRawClientOptions(), "client without a certificate in Required mode", cancellationToken).ConfigureAwait(false);
            await using RawRpcTestConnection trusted = await UpgradeAsync(required.Application.NfsPort, nfs, TlsTestCertificates.CreateRawClientOptions(clientCertificate: TlsTestCertificates.Client), cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(await trusted.CallAsync(TransportSuiteSupport.CreateNullCall(20, 100003, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL with a trusted certificate in Required mode");
        }

        private static async Task GssInsideTlsAsync(CancellationToken cancellationToken)
        {
            RpcSecGssComplianceMechanism mechanism = new RpcSecGssComplianceMechanism();
            await using RpcSecGssComplianceServer server = await RpcSecGssComplianceServer.StartAsync(mechanism, cancellationToken, TlsTestCertificates.CreateServerOptions()).ConfigureAwait(false);
            RpcComplianceListener nfs = RpcComplianceListener.All.First(static listener => listener.Name == "NFSv3");
            await using RawRpcTestConnection connection = await UpgradeAsync(server.NfsPort, nfs, TlsTestCertificates.CreateRawClientOptions(), cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope init = await connection.CallAsync(RpcSecGssComplianceClient.CreateInitCall(21, 100003, 3, RpcSecGssProcedure.Init, ReadOnlyMemory<byte>.Empty, "single"), cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(init, accept_stat.SUCCESS, "RPCSEC_GSS INIT inside TLS");
            RpcSecGssInitResult result = RpcSecGssInitResultCodec.Read(init.ProcedurePayload);
            RpcMessageEnvelope data = await connection.CallAsync(RpcSecGssComplianceClient.CreateDataCall(22, 100003, 3, 0, result.ContextHandle, 1, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(data, accept_stat.SUCCESS, "RPCSEC_GSS DATA inside TLS without channel bindings");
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
