namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for ONC RPC version 2 (RFC 5531).
    /// </summary>
    internal static class OncRpcComplianceCatalog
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
