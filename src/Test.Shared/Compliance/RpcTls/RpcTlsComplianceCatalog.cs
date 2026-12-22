namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for RPC-with-TLS (RFC 9289).
    /// </summary>
    internal static class RpcTlsComplianceCatalog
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
