namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 4.1 (RFC 8881, RFC 5662), in the suite <c>Compliance-NFSv4-1</c>.
    /// </summary>
    internal static class NfsV41ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NfsV41SessionComplianceCases.Create());
            cases.AddRange(NfsV41NamespaceComplianceCases.Create());
            cases.AddRange(NfsV41DataComplianceCases.Create());
            cases.AddRange(NfsV41StateComplianceCases.Create());
            cases.AddRange(NfsV41ClientComplianceCases.Create());
            cases.AddRange(NfsV41CallbackComplianceCases.Create());
            cases.AddRange(NfsV41KnfsdClientComplianceCases.Create());
            cases.AddRange(NfsV41GenericComplianceCases.Create());
            cases.AddRange(NfsV41RemovedOpenFileComplianceCases.Create());
            cases.AddRange(NfsV41XdrComplianceCases.Create());
            cases.AddRange(NfsV41SpecialFileComplianceCases.Create());
            cases.AddRange(NfsV41DelegationComplianceCases.Create());
            cases.AddRange(NfsV41DelegationClusterCases.Create());
            cases.AddRange(NfsV41DelegationCrossListenerCases.Create());
            return cases;
        }
    }
}
