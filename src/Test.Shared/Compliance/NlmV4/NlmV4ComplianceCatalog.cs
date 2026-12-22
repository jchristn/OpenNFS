namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for NLM version 4 (RFC 1813 Appendix II, program 100021 version 4; procedure semantics
    /// in X/Open XNFS Chapter 10). RFC 1813 lists no per-procedure errors for NLM, so each entry lists the nlm4_stats
    /// values (RFC 1813 6.1.4) its result can carry and GARBAGE_ARGS (RFC 5531 Section 9) where it takes arguments.
    /// The _MSG procedures and the GRANTED callback are answered asynchronously: the server sends TEST_RES, LOCK_RES,
    /// CANCEL_RES, UNLOCK_RES (after a _MSG) and GRANTED or GRANTED_MSG (when a blocked lock is granted) to the
    /// client's own lock manager, so those are callback procedures here.
    /// </summary>
    internal static class NlmV4ComplianceCatalog
    {
        private const string Spec = "RFC 1813 6.2";

        private const string CoreSuite = "NlmSuites.";

        /// <summary>
        /// Creates the entries, in procedure order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            string[] testErrors = { "NLM4_DENIED", "NLM4_DENIED_NOLOCKS", "NLM4_DENIED_GRACE_PERIOD", "NLM4_STALE_FH", "NLM4_FBIG", "NLM4_FAILED", "GARBAGE_ARGS" };
            string[] lockErrors = { "NLM4_DENIED", "NLM4_DENIED_NOLOCKS", "NLM4_BLOCKED", "NLM4_DENIED_GRACE_PERIOD", "NLM4_DEADLCK", "NLM4_ROFS", "NLM4_STALE_FH", "NLM4_FBIG", "NLM4_FAILED", "GARBAGE_ARGS" };
            string[] cancelErrors = { "NLM4_DENIED", "NLM4_DENIED_GRACE_PERIOD", "NLM4_FAILED", "GARBAGE_ARGS" };
            string[] unlockErrors = { "NLM4_DENIED_GRACE_PERIOD", "NLM4_STALE_FH", "NLM4_FBIG", "NLM4_FAILED", "GARBAGE_ARGS" };
            string[] shareErrors = { "NLM4_DENIED", "NLM4_DENIED_NOLOCKS", "NLM4_DENIED_GRACE_PERIOD", "NLM4_ROFS", "NLM4_STALE_FH", "NLM4_FAILED", "GARBAGE_ARGS" };
            string[] messageErrors = { "GARBAGE_ARGS" };
            const string MessageNote = "The server runs the request; its result is returned in the matching _RES callback (see the callback entries).";
            const string ResultsNote = "Results the server sends to the client's lock manager after a _MSG request.";

            return new List<ComplianceEntry>
            {
                Entry("NULL", 0, ComplianceEntryKind.Procedure, "RFC 1813 6.2.0", null, ComplianceImplementation.Implemented, ComplianceImplementation.Implemented, new[] { CoreSuite + "LockUnlockRoundTripPositive" }, null),
                Entry("TEST", 1, ComplianceEntryKind.Procedure, Spec, testErrors, ComplianceImplementation.Implemented, ComplianceImplementation.Implemented, new[] { CoreSuite + "LockConflictAndCancelNegative", CoreSuite + "GroupedClientLockApisOverTcpPositive" }, null),
                Entry("LOCK", 2, ComplianceEntryKind.Procedure, Spec, lockErrors, ComplianceImplementation.Implemented, ComplianceImplementation.Implemented, new[] { CoreSuite + "LockUnlockRoundTripPositive", CoreSuite + "BlockingLockWakeupPositive", CoreSuite + "ReclaimAfterServerRestartPositive" }, null),
                Entry("CANCEL", 3, ComplianceEntryKind.Procedure, Spec, cancelErrors, ComplianceImplementation.Implemented, ComplianceImplementation.Implemented, new[] { CoreSuite + "LockConflictAndCancelNegative" }, null),
                Entry("UNLOCK", 4, ComplianceEntryKind.Procedure, Spec, unlockErrors, ComplianceImplementation.Implemented, ComplianceImplementation.Implemented, new[] { CoreSuite + "LockUnlockRoundTripPositive" }, null),
                Entry("GRANTED", 5, ComplianceEntryKind.CallbackProcedure, Spec, cancelErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, new[] { CoreSuite + "GrantedCallbackFlowPositive", CoreSuite + "GrantedCallbackFlowNegative" }, "The server answers a blocking LOCK it cannot grant with NLM4_BLOCKED, but OpenNfsServerApplication wires the no-op granted-callback dispatcher, so NLMPROC4_GRANTED never reaches the client's lock manager when the lock is later granted; the client must poll. A GRANTED sent to this server matches no blocked request and is answered NLM4_DENIED."),
                Entry("TEST_MSG", 6, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, MessageNote),
                Entry("LOCK_MSG", 7, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, MessageNote),
                Entry("CANCEL_MSG", 8, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, MessageNote),
                Entry("UNLOCK_MSG", 9, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, MessageNote),
                Entry("GRANTED_MSG", 10, ComplianceEntryKind.CallbackProcedure, Spec, messageErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, null, "The asynchronous form of the GRANTED callback; never sent (see GRANTED)."),
                Entry("TEST_RES", 11, ComplianceEntryKind.CallbackProcedure, Spec, messageErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, null, ResultsNote + " Never sent: the server runs a TEST_MSG and drops the result, so an asynchronous client never learns it."),
                Entry("LOCK_RES", 12, ComplianceEntryKind.CallbackProcedure, Spec, messageErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, null, ResultsNote + " Never sent (see TEST_RES)."),
                Entry("CANCEL_RES", 13, ComplianceEntryKind.CallbackProcedure, Spec, messageErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, null, ResultsNote + " Never sent (see TEST_RES)."),
                Entry("UNLOCK_RES", 14, ComplianceEntryKind.CallbackProcedure, Spec, messageErrors, ComplianceImplementation.Missing, ComplianceImplementation.NotApplicable, null, ResultsNote + " Never sent (see TEST_RES)."),
                Entry("GRANTED_RES", 15, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, "The client's answer to a GRANTED_MSG; the server acknowledges it."),
                Entry("SHARE", 20, ComplianceEntryKind.Procedure, Spec, shareErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, "DOS share reservations held in memory for the life of the server; the client has no typed SHARE call."),
                Entry("UNSHARE", 21, ComplianceEntryKind.Procedure, Spec, shareErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, "See SHARE."),
                Entry("NM_LOCK", 22, ComplianceEntryKind.Procedure, Spec, lockErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, "Non-monitored LOCK: the server does not register the client with the status monitor."),
                Entry("FREE_ALL", 23, ComplianceEntryKind.Procedure, Spec, messageErrors, ComplianceImplementation.Implemented, ComplianceImplementation.NotApplicable, null, "Releases the byte-range locks the NLM service granted to the caller name, its share reservations and its blocked requests."),
            };
        }

        private static ComplianceEntry Entry(
            string name,
            uint number,
            ComplianceEntryKind kind,
            string specification,
            IReadOnlyList<string>? errors,
            ComplianceImplementation server,
            ComplianceImplementation client,
            IReadOnlyList<string>? existingCases,
            string? notes)
        {
            return new ComplianceEntry(
                ComplianceProtocol.NlmV4,
                kind,
                name,
                number,
                ComplianceRequirement.Required,
                specification,
                errors,
                server,
                client,
                existingCases: existingCases,
                notes: notes);
        }
    }
}
