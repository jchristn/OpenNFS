namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for ONC RPC version 2 (RFC 5531): the call and reply rules every OpenNFS listener
    /// follows, the accepted and rejected reply statuses, authentication flavors, and record marking.
    /// </summary>
    internal static class OncRpcComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            const ComplianceImplementation Yes = ComplianceImplementation.Implemented;
            const ComplianceImplementation No = ComplianceImplementation.NotApplicable;
            return new List<ComplianceEntry>
            {
                Rule("CALL_REPLY", ComplianceRequirement.Required, "RFC 5531 9", null, Yes, Yes,
                    new[] { "RpcTransportSuites.AcceptedReplyRoundTrip", "RpcTransportSuites.ClientTransportPipelineHandlesTimeoutAndReplyValidation" },
                    "Every call is answered with a REPLY carrying the call's xid; the client matches replies to calls by xid."),
                Rule("NULL_PROCEDURE", ComplianceRequirement.Required, "RFC 5531 12.1", null, Yes, Yes,
                    new[] { "SinglePortSuites.NullProcedureAnswersForBothVersions" },
                    "Procedure 0 of every program takes no arguments and returns no results."),
                Rule("RPC_MISMATCH", ComplianceRequirement.Required, "RFC 5531 9", new[] { "RPC_MISMATCH" }, Yes, Yes, null,
                    "A call whose rpcvers is not 2 is rejected with MSG_DENIED RPC_MISMATCH and low = high = 2."),
                Rule("PROG_UNAVAIL", ComplianceRequirement.Required, "RFC 5531 9", new[] { "PROG_UNAVAIL" }, Yes, Yes,
                    new[] { "SinglePortSuites.OtherProgramGetsProgUnavail" },
                    "A call for a program the listener does not serve is accepted with PROG_UNAVAIL and void reply data."),
                Rule("PROG_MISMATCH", ComplianceRequirement.Required, "RFC 5531 9", new[] { "PROG_MISMATCH" }, Yes, Yes,
                    new[] { "SinglePortSuites.UnsupportedProgramVersionGetsProgMismatchWithRange", "SinglePortSuites.V3DisabledGetsProgMismatchFourToFour" },
                    "A call for an unserved version gets PROG_MISMATCH with the lowest and highest served versions."),
                Rule("PROC_UNAVAIL", ComplianceRequirement.Required, "RFC 5531 9", new[] { "PROC_UNAVAIL" }, Yes, Yes, null,
                    "A call for an undefined procedure gets PROC_UNAVAIL."),
                Rule("GARBAGE_ARGS", ComplianceRequirement.Required, "RFC 5531 9", new[] { "GARBAGE_ARGS" }, Yes, No,
                    new[] { "SinglePortSuites.MalformedCompoundGetsGarbageArgs" },
                    "Arguments that cannot be decoded get GARBAGE_ARGS."),
                Rule("SYSTEM_ERR", ComplianceRequirement.Required, "RFC 5531 9", new[] { "SYSTEM_ERR" }, Yes, No, null,
                    "A server-side failure that is not a protocol error (for example a host export provider that throws) gets SYSTEM_ERR."),
                Rule("AUTH_NONE", ComplianceRequirement.Required, "RFC 5531 10.1", null, Yes, Yes, null,
                    "AUTH_NONE calls are accepted and every reply to an AUTH_NONE or AUTH_SYS call carries an AUTH_NONE verifier."),
                Rule("AUTH_SYS", ComplianceRequirement.Optional, "RFC 5531 Appendix A", new[] { "AUTH_BADCRED" }, Yes, Yes, null,
                    "authsys_parms (stamp, machinename<255>, uid, gid, gids<16>) is decoded; a body that does not decode as authsys_parms is AUTH_BADCRED. The server never issues AUTH_SHORT verifiers, which Appendix A leaves to the server."),
                Rule("AUTH_ERROR", ComplianceRequirement.Required, "RFC 5531 9", new[] { "AUTH_BADCRED", "AUTH_REJECTEDCRED", "AUTH_BADVERF", "AUTH_REJECTEDVERF", "AUTH_TOOWEAK" }, Yes, Yes, null,
                    "A credential the server refuses is rejected with MSG_DENIED AUTH_ERROR and an auth_stat. AUTH_REJECTEDVERF and AUTH_BADVERF are never produced: AUTH_NONE and AUTH_SYS verifiers carry no checkable data and RPCSEC_GSS header checksums fail with RPCSEC_GSS_CREDPROBLEM (RFC 2203 5.3.3.4.2)."),
                Rule("RECORD_MARKING", ComplianceRequirement.Required, "RFC 5531 11", null, Yes, Yes,
                    new[] { "RpcTransportSuites.RecordMarkingFragmentation", "RpcTransportSuites.TcpTransportBackpressure" },
                    "Calls split across several fragments (including empty ones) are reassembled; replies end with a last-fragment header."),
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
                ComplianceProtocol.OncRpc,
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
