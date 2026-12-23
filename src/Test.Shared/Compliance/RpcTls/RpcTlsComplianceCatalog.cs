namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for RPC-with-TLS (RFC 9289): the AUTH_TLS probe, the TLS requirements, peer
    /// authentication and the security considerations an implementation must follow.
    /// </summary>
    internal static class RpcTlsComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            const ComplianceImplementation Yes = ComplianceImplementation.Implemented;
            const ComplianceImplementation No = ComplianceImplementation.NotApplicable;
            const ComplianceImplementation Missing = ComplianceImplementation.Missing;
            const ComplianceRequirement Required = ComplianceRequirement.Required;
            return new List<ComplianceEntry>
            {
                Rule("SAME_PORTS", Required, "RFC 9289 4.1", null, Yes, Yes,
                    new[] { "RpcTlsSuites.SinglePortListenerUpgradesToTls" },
                    "Every listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, 4.1, 4.2 and the single port) offers RPC-with-TLS on the port it serves cleartext on; the client probes the port it would use anyway."),
                Rule("AUTH_TLS_PROBE", Required, "RFC 9289 4.1", null, Yes, Yes,
                    new[] { "RpcTlsSuites.ProbeIsAnsweredWithStartTls", "RpcTlsSuites.OpenNfsClientMountsAndReadsOverTls" },
                    "The server answers a NULL call with AUTH_TLS, a zero-length credential and an AUTH_NONE verifier with MSG_ACCEPTED SUCCESS and an AUTH_NONE verifier holding the 8 bytes STARTTLS; the client sends exactly that probe and its ClientHello on the same connection."),
                Rule("PROBE_NOT_OFFERED", Required, "RFC 9289 4.1", null, Yes, Yes,
                    new[] { "RpcTlsSuites.ProbeWithoutTlsConfiguredIsNotOffered", "RpcTlsSuites.ClientThatRequiresTlsFailsWhenNotOffered" },
                    "A server without TLS answers the probe without STARTTLS and keeps the connection in cleartext; a client that gets no STARTTLS sends no ClientHello and, by policy, fails (RequireTls) or continues in cleartext."),
                Rule("AUTH_TLS_NON_NULL", Required, "RFC 9289 4.1", new[] { "AUTH_BADCRED" }, Yes, No,
                    new[] { "RpcTlsSuites.AuthTlsOnNonNullProcedureGetsBadCred" },
                    "AUTH_TLS on any procedure other than NULL is rejected with MSG_DENIED AUTH_ERROR AUTH_BADCRED."),
                Rule("PROBE_INSIDE_TLS", Required, "RFC 9289 4.1", new[] { "AUTH_BADCRED" }, Yes, No,
                    new[] { "RpcTlsSuites.ProbeInsideTlsGetsBadCred" },
                    "An AUTH_TLS probe inside an established TLS session is rejected with AUTH_BADCRED and the session keeps working."),
                Rule("PROBE_CREDENTIAL_LENGTH", Required, "RFC 9289 4.1", new[] { "AUTH_BADCRED" }, Yes, Yes,
                    new[] { "RpcTlsSuites.MalformedProbeGetsBadCred" },
                    "The probe credential MUST be zero length: the server rejects a non-empty AUTH_TLS body with AUTH_BADCRED (the RFC leaves the server reaction open; BADCRED is the reply Section 4.1 gives for other misuse of AUTH_TLS)."),
                Rule("PEER_IDENTITY_REQUEST", Required, "RFC 9289 4.2", null, Yes, Yes,
                    new[] { "RpcTlsSuites.MutualTlsClientCertificateReachesCallerContext" },
                    "The server requests a client certificate in every handshake (ClientCertificateMode None is not offered); the client presents one when configured with RpcTlsClientOptions.ClientCertificate."),
                Rule("MUTUAL_AUTHENTICATION", Required, "RFC 9289 4.2, 5.2.1", null, Yes, Yes,
                    new[] { "RpcTlsSuites.MutualTlsRequiredRejectsClientWithoutCertificate", "RpcTlsSuites.MutualTlsRequiredAcceptsTrustedClientCertificate", "RpcTlsSuites.UntrustedClientCertificateIsRejected", "RpcTlsSuites.HostValidatorDecidesClientCertificate" },
                    "A presented client certificate is validated against the configured chain policy (RFC 5280 Section 6) and the host validator; a failed validation rejects the association. The (serial number, issuer) identity reaches NfsCallerContext."),
                Rule("GSS_CHANNEL_BINDING", Required, "RFC 9289 4.2.1", null, Missing, Missing, null,
                    "RPCSEC_GSS contexts established inside TLS are not bound to the session with the tls-exporter channel binding: IRpcSecGssMechanism and the client's NegotiateAuthentication use carry no channel bindings. The server and client run RPCSEC_GSS over TLS without them."),
                Rule("TLS13_ONLY", Required, "RFC 9289 5", null, Yes, Yes,
                    new[] { "RpcTlsSuites.UpgradeNegotiatesTls13WithSunRpcAlpn", "RpcTlsSuites.Tls12OnlyClientIsRejected" },
                    "Both sides enable TLS 1.3 only; a TLS 1.2 peer cannot establish a session."),
                Rule("ALPN_SUNRPC", Required, "RFC 9289 5", null, Yes, Yes,
                    new[] { "RpcTlsSuites.ClientWithoutAlpnIsRejected" },
                    "The client offers ALPN sunrpc and refuses a session where the server did not select it; the server selects only sunrpc and refuses a client that does not offer it."),
                Rule("SPURIOUS_DATA", Required, "RFC 9289 5.1.1", null, Yes, No,
                    new[] { "RpcTlsSuites.SpuriousDataAfterProbeDropsConnection" },
                    "Data other than a ClientHello after STARTTLS is discarded without response and the connection is dropped."),
                Rule("DTLS_UDP", Required, "RFC 9289 5.1.2", null, No, No, null,
                    "OpenNFS serves and calls RPC over TCP only, so DTLS on UDP does not apply."),
                Rule("SERVER_CERTIFICATE_VALIDATION", Required, "RFC 9289 5.2.1", null, No, Yes,
                    new[] { "RpcTlsSuites.OpenNfsClientMountsAndReadsOverTls" },
                    "The client validates the server certificate path (RFC 5280 Section 6) against the configured chain policy or the system store and checks the DNS-ID or iPAddress subjectAltName against RpcTlsClientOptions.TargetHost (RFC 6125 Section 6)."),
                Rule("PRE_SHARED_KEYS", ComplianceRequirement.Optional, "RFC 9289 5.2.2", null, No, No, null,
                    "Only X.509 PKIX peer authentication is offered; TLS pre-shared keys are not, which the RFC allows."),
                Rule("NO_ZERO_RTT", ComplianceRequirement.MustNotImplement, "RFC 9289 6", null, No, No, null,
                    "0-RTT data is never sent or accepted: SslStream does not support TLS 1.3 early data."),
                Rule("AUDIT_LOG", Required, "RFC 9289 6.1", null, Yes, Missing,
                    new[] { "RpcTlsSuites.CleartextCallsSeeCleartextSecurity", "RpcTlsSuites.TlsRequiredListenerRefusesCleartext" },
                    "The server writes an RpcTlsAuditRecord (Established, HandshakeFailed, NotOffered, CleartextRefused, Cleartext) with the listener, peer and negotiated security for every security mode selection. The client exposes the selected security (RpcTlsClientConnection.Security) but writes no audit log."),
                Rule("TLS_REQUIRED_POLICY", ComplianceRequirement.Recommended, "RFC 9289 6.1.1, 6.4", null, Yes, Yes,
                    new[] { "RpcTlsSuites.TlsRequiredListenerRefusesCleartext", "RpcTlsSuites.TlsRequiredListenerServesUpgradedClient", "RpcTlsSuites.ClientThatRequiresTlsFailsWhenNotOffered" },
                    "A listener can require TLS (cleartext calls other than the probe get AUTH_ERROR AUTH_TOOWEAK, RFC 5531 Section 9) and a client can require it (RequireTls, the default), so a STRIPTLS attacker cannot force a silent fallback to cleartext."),
            };
        }

        private static ComplianceEntry Rule(
            string name,
            ComplianceRequirement requirement,
            string specification,
            IReadOnlyList<string>? errors,
            ComplianceImplementation server,
            ComplianceImplementation client,
            IReadOnlyList<string>? existing,
            string notes)
        {
            return new ComplianceEntry(
                ComplianceProtocol.RpcTls,
                ComplianceEntryKind.Behavior,
                name,
                null,
                requirement,
                specification,
                errors,
                server,
                client,
                existingCases: existing,
                notes: notes);
        }
    }
}
