namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NFS version 4.0 (RFC 7530, RFC 7531), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NfsV40)</c>.
    /// </summary>
    internal static class NfsV40ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(Nfs40CompoundComplianceCases.Create());
            cases.AddRange(Nfs40NamespaceComplianceCases.Create());
            cases.AddRange(Nfs40AttributeComplianceCases.Create());
            cases.AddRange(Nfs40AttributeStrictComplianceCases.Create());
            cases.AddRange(Nfs40IoComplianceCases.Create());
            cases.AddRange(Nfs40ClientStateComplianceCases.Create());
            cases.AddRange(Nfs40ClientIdentityComplianceCases.Create());
            cases.AddRange(Nfs40OpenComplianceCases.Create());
            cases.AddRange(Nfs40LockComplianceCases.Create());
            cases.AddRange(Nfs40StateIdComplianceCases.Create());
            cases.AddRange(Nfs40OpenUpgradeComplianceCases.Create());
            cases.AddRange(Nfs40LockStateLifetimeComplianceCases.Create());
            cases.AddRange(Nfs40DelegationComplianceCases.Create());
            cases.AddRange(Nfs40CallbackComplianceCases.Create());
            cases.AddRange(Nfs40RemovedOpenFileComplianceCases.Create());
            cases.AddRange(Nfs40XdrComplianceCases.Create());
            cases.AddRange(Nfs40ClientComplianceCases.Create());
            return cases;
        }
    }
}
