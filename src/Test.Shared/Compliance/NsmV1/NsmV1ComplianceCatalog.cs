namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for NSM version 1 (X/Open XNFS).
    /// </summary>
    internal static class NsmV1ComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            return Array.Empty<ComplianceEntry>();
        }
    }
}
