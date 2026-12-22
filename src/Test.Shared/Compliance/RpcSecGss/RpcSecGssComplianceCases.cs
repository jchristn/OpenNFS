namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for RPCSEC_GSS version 1 (RFC 2203), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.RpcSecGss)</c>.
    /// </summary>
    internal static class RpcSecGssComplianceCases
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
