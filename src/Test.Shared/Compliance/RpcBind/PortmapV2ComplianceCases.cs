namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for port mapper version 2 (RFC 1833 Section 3), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.PortmapV2)</c>.
    /// </summary>
    internal static class PortmapV2ComplianceCases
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
