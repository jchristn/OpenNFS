namespace Test.Shared.Compliance
{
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
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(RpcSecGssServerComplianceCases.Create());
            cases.AddRange(RpcSecGssKerberosComplianceCases.Create());
            cases.AddRange(RpcSecGssClientComplianceCases.Create());
            cases.AddRange(RpcSecGssXdrComplianceCases.Create());
            return cases;
        }
    }
}
