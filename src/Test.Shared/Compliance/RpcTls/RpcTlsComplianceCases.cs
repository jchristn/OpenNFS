namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for RPC-with-TLS (RFC 9289), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.RpcTls)</c>.
    /// </summary>
    internal static class RpcTlsComplianceCases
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
