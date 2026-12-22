namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for rpcbind version 4 (RFC 1833 Section 2), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.RpcBindV4)</c>.
    /// </summary>
    internal static class RpcBindV4ComplianceCases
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
