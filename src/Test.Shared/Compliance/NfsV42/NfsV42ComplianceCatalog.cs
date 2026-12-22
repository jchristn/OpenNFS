namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for NFS version 4.2 (RFC 7862, RFC 7863).
    /// </summary>
    internal static class NfsV42ComplianceCatalog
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
