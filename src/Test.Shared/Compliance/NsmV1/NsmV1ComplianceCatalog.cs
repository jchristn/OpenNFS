namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for the Network Status Monitor version 1 (program 100024; X/Open XNFS Chapter 11,
    /// sm_inter.x). Every procedure is REQUIRED. sm_stat_res carries STAT_SUCC or STAT_FAIL; procedures that take
    /// arguments also list GARBAGE_ARGS (RFC 5531 Section 9).
    /// </summary>
    internal static class NsmV1ComplianceCatalog
    {
        private const string Spec = "X/Open XNFS 11";

        /// <summary>
        /// Creates the entries, in procedure order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            string[] existing = { "NsmSuites.MonitorNotifyRecoveryPositive", "NsmSuites.MonitorNotifyRecoveryNegative" };
            return new List<ComplianceEntry>
            {
                Entry("SM_NULL", 0, null, existing),
                Entry("SM_STAT", 1, new[] { "STAT_FAIL", "GARBAGE_ARGS" }, existing),
                Entry("SM_MON", 2, new[] { "STAT_FAIL", "GARBAGE_ARGS" }, existing),
                Entry("SM_UNMON", 3, new[] { "GARBAGE_ARGS" }, existing),
                Entry("SM_UNMON_ALL", 4, new[] { "GARBAGE_ARGS" }, existing),
                Entry("SM_SIMU_CRASH", 5, null, existing),
                Entry("SM_NOTIFY", 6, new[] { "GARBAGE_ARGS" }, existing),
            };
        }

        private static ComplianceEntry Entry(string name, uint number, IReadOnlyList<string>? errors, IReadOnlyList<string> existingCases)
        {
            return new ComplianceEntry(
                ComplianceProtocol.NsmV1,
                ComplianceEntryKind.Procedure,
                name,
                number,
                ComplianceRequirement.Required,
                Spec,
                errors,
                ComplianceImplementation.Implemented,
                ComplianceImplementation.NotApplicable,
                existingCases: existingCases);
        }
    }
}
