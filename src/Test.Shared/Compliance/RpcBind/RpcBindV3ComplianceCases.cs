namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for rpcbind version 3 (RFC 1833 Section 2), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.RpcBindV3)</c>.
    /// </summary>
    internal static class RpcBindV3ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return RpcBindVersionComplianceCases.Create(ComplianceProtocol.RpcBindV3, 3);
        }
    }
}
