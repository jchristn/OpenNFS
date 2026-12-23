namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for NLM version 4 (RFC 1813 Appendix II), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.NlmV4)</c>.
    /// </summary>
    internal static class NlmV4ComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NlmV4ServerCases.Create());
            cases.AddRange(NlmV4XdrCases.Create());
            cases.AddRange(NlmV4ClientCases.Create());
            return cases;
        }
    }
}
