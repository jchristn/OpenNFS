namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 3 (RFC 1813), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NfsV3)</c>.
    /// </summary>
    internal static class NfsV3ComplianceCases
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
