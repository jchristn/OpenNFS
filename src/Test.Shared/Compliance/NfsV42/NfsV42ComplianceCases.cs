namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 4.2 (RFC 7862, RFC 7863), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NfsV42)</c>.
    /// </summary>
    internal static class NfsV42ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            NfsV42ComplianceCoreCases.AddTo(cases);
            NfsV42ComplianceSessionCases.AddTo(cases);
            NfsV42ComplianceFileHandleCases.AddTo(cases);
            NfsV42ComplianceDataCases.AddTo(cases);
            NfsV42ComplianceTableCases.AddTo(cases);
            NfsV42ComplianceXdrCases.AddTo(cases);
            NfsV42ComplianceClientCases.AddTo(cases);
            NfsV42DelegationComplianceCases.AddTo(cases);
            return cases;
        }
    }
}
