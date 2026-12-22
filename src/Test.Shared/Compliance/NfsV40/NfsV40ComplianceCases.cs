namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 4.0 (RFC 7530, RFC 7531), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NfsV40)</c>.
    /// </summary>
    internal static class NfsV40ComplianceCases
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
