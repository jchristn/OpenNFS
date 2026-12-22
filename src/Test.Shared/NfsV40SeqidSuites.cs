namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Touchstone suite for NFSv4.0 seqid sequencing and OPEN result flags.
    /// </summary>
    public static class NfsV40SeqidSuites
    {
        /// <summary>
        /// Creates the suite.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: "NfsV40SeqidSuites",
                displayName: "NFSv4.0 Seqid Sequencing",
                cases: new List<TestCaseDescriptor>(NfsV40SeqidCases.CreateCases()));
        }
    }
}
