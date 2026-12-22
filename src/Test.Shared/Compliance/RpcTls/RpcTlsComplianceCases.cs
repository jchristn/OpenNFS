namespace Test.Shared.Compliance
{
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
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(RpcTlsServerComplianceCases.Create());
            cases.AddRange(RpcTlsClientComplianceCases.Create());
            return cases;
        }
    }
}
