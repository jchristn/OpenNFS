namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for NFS version 4.1 (RFC 8881, RFC 5662).
    /// </summary>
    internal static class NfsV41ComplianceCatalog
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
