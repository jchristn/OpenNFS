namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for ONC RPC version 2 (RFC 5531), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.OncRpc)</c>.
    /// </summary>
    internal static class OncRpcComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(OncRpcServerComplianceCases.Create());
            cases.AddRange(OncRpcClientComplianceCases.Create());
            return cases;
        }
    }
}
