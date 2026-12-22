namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for MOUNT version 3 (RFC 1813 Appendix I), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.MountV3)</c>.
    /// </summary>
    internal static class MountV3ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(MountV3ServerCases.Create());
            cases.AddRange(MountV3XdrCases.Create());
            cases.AddRange(MountV3ClientCases.Create());
            return cases;
        }
    }
}
