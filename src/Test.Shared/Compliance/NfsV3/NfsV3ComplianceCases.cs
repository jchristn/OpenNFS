namespace Test.Shared.Compliance
{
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
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NfsV3ServerAttributeCases.Create());
            cases.AddRange(NfsV3ServerLookupReadCases.Create());
            cases.AddRange(NfsV3ServerWriteCases.Create());
            cases.AddRange(NfsV3ServerCreateCases.Create());
            cases.AddRange(NfsV3ServerRemoveRenameCases.Create());
            cases.AddRange(NfsV3ServerReadDirCases.Create());
            cases.AddRange(NfsV3ServerHandleCases.Create());
            cases.AddRange(NfsV3XdrCases.Create());
            cases.AddRange(NfsV3ClientCases.Create());
            cases.AddRange(NfsV3KnfsdClientCases.Create());
            return cases;
        }
    }
}
