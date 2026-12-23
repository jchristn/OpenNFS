namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for RPCSEC_GSS version 1 (RFC 2203): the four control and data procedures
    /// (<c>rpc_gss_proc_t</c>) and the rules of the data exchange.
    /// </summary>
    internal static class RpcSecGssComplianceCatalog
    {
        private const string ListenerNote = " The server runs RPCSEC_GSS on every listener (one shared authenticator) when a mechanism is registered (OpenNfsServerBuilder.UseRpcSecGssMechanism); without one, RPCSEC_GSS calls get AUTH_ERROR AUTH_TOOWEAK. These cases run on the MOUNTv3 and NFSv3 listeners; HardeningGssSuites run creation, sequencing and protection on NLM, NSM and NFSv4.0, 4.1 and 4.2 as well.";

        private const string ClientNote = " OpenNfsClient (WithRpcSecGssKerberos) is Kerberos-only through NegotiateAuthentication and needs the net10.0 build, because .NET 8 exposes no GSS_GetMIC or GSS_VerifyMIC; it creates one context per call.";

        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            const ComplianceProtocol P = ComplianceProtocol.RpcSecGss;
            const ComplianceImplementation Yes = ComplianceImplementation.Implemented;
            const ComplianceImplementation No = ComplianceImplementation.NotApplicable;
            const ComplianceImplementation Missing = ComplianceImplementation.Missing;
            const ComplianceRequirement Required = ComplianceRequirement.Required;
            return new List<ComplianceEntry>
            {
                new ComplianceEntry(P, ComplianceEntryKind.Procedure, "RPCSEC_GSS_DATA", 0, Required, "RFC 2203 5.3",
                    new[] { "RPCSEC_GSS_CREDPROBLEM", "RPCSEC_GSS_CTXPROBLEM", "AUTH_BADCRED", "GARBAGE_ARGS" }, Yes, Yes,
                    notes: "The server checks version, service, handle, the header MIC and the sequence window, unprotects integrity and privacy arguments, and answers with the MIC of seq_num and protected results." + ListenerNote + ClientNote + " The client sends service none only, signs the header and checks the reply verifier; a retransmission by the transport pipeline reuses the sequence number although Section 5.3.3.1 asks for a new one."),
                new ComplianceEntry(P, ComplianceEntryKind.Procedure, "RPCSEC_GSS_INIT", 1, Required, "RFC 2203 5.2.2, 5.2.3",
                    new[] { "AUTH_REJECTEDCRED", "AUTH_BADCRED" }, Yes, Yes,
                    existingCases: new[] { "SecuritySuites.RpcSecGssContextEstablishment", "SecuritySuites.InitArgumentsAndResultRoundTrip" },
                    notes: "rpc_gss_init_res carries the handle, gss_major, gss_minor, the server-chosen seq_window (default 128, configurable through RpcSecGssServerOptions.SequenceWindowSize) and the token; a GSS_S_COMPLETE reply is verified with the MIC of seq_window, others carry a NULL verifier, and a failed creation has NULL handle and token." + ListenerNote + ClientNote + " The client sends creation requests on NULLPROC with a NULL verifier and checks the seq_window MIC."),
                new ComplianceEntry(P, ComplianceEntryKind.Procedure, "RPCSEC_GSS_CONTINUE_INIT", 2, Required, "RFC 2203 5.2.2, 5.2.3.1.1",
                    new[] { "AUTH_BADCRED" }, Yes, Yes,
                    notes: "Continues a context the mechanism answered with GSS_S_CONTINUE_NEEDED; the handle does not change." + ClientNote),
                new ComplianceEntry(P, ComplianceEntryKind.Procedure, "RPCSEC_GSS_DESTROY", 3, Required, "RFC 2203 5.4",
                    new[] { "RPCSEC_GSS_CREDPROBLEM" }, Yes, Yes,
                    notes: "DESTROY is checked like a data request (header MIC, sequence window), answered with the MIC of seq_num, and then deletes the context from the store and the mechanism." + ClientNote + " The client destroys its context after each call."),
                new ComplianceEntry(P, ComplianceEntryKind.Behavior, "SEQUENCE_WINDOW", null, Required, "RFC 2203 5.3.3.1",
                    null, Yes, No,
                    existingCases: new[] { "SecuritySuites.RpcSecGssSequenceWindow", "SecuritySuites.SequenceWindowAcceptsAndRejectsExpectedValues" },
                    notes: "A window of seq_window sequence numbers per context (the value advertised in rpc_gss_init_res, default 128) moves forward only after the header MIC verifies; replays and numbers below the window are discarded without a reply."),
                new ComplianceEntry(P, ComplianceEntryKind.Behavior, "INTEGRITY_SERVICE", null, Required, "RFC 2203 5.3.2.2",
                    null, Yes, Missing,
                    notes: "The server verifies rpc_gss_integ_data arguments and returns integrity-protected results. The client sends service none only (OpenNfsRpcGssService.Integrity is refused as unsupported)."),
                new ComplianceEntry(P, ComplianceEntryKind.Behavior, "PRIVACY_SERVICE", null, Required, "RFC 2203 5.3.2.3",
                    null, Yes, Missing,
                    notes: "The server unwraps rpc_gss_priv_data arguments and wraps the results. The client sends service none only (OpenNfsRpcGssService.Privacy is refused as unsupported)."),
                new ComplianceEntry(P, ComplianceEntryKind.Behavior, "CONTEXT_CLEANUP", null, ComplianceRequirement.Recommended, "RFC 2203 5.4",
                    null, Missing, No,
                    notes: "RpcSecGssInMemoryContextStore keeps a context until DESTROY; it has no LRU or aging. A mechanism that forgets a context (OpenNfsKerberosMechanism ages idle ones by IdleContextLifetime) makes its calls fail with RPCSEC_GSS_CREDPROBLEM, but the store entry stays."),
            };
        }
    }
}
