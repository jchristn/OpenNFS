namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NSM version 1 (X/Open XNFS), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NsmV1)</c>.
    /// </summary>
    internal static class NsmV1ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NsmV1ServerCases.Create());
            cases.AddRange(NsmV1XdrCases.Create());
            return cases;
        }
    }
}
