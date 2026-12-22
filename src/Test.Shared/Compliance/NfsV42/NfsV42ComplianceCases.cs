namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 4.2 (RFC 7862, RFC 7863), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NfsV42)</c>.
    /// </summary>
    internal static class NfsV42ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return Array.Empty<TestCaseDescriptor>();
        }
    }
}
