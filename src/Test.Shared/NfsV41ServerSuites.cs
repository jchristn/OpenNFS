namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Touchstone suite for the server-owned NFSv4.1 implementation (RFC 8881): attribute codec, COMPOUND and
    /// session rules, per-operation normal and error paths, and the Linux kernel client and pynfs interop runs.
    /// </summary>
    public static class NfsV41ServerSuites
    {
        /// <summary>
        /// The suite identifier.
        /// </summary>
        public const string SuiteId = "NfsV41ServerSuites";

        /// <summary>
        /// Creates the suite descriptor.
        /// </summary>
        /// <returns>The configured suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NfsV41AttributeCodecCases.CreateCases());
            cases.AddRange(NfsV41ServerSessionCases.CreateCases());
            cases.AddRange(NfsV41ServerStateCases.CreateCases());
            cases.AddRange(NfsV41ServerFileCases.CreateCases());
            cases.AddRange(NfsV41ServerSeamCases.CreateCases());
            cases.AddRange(NfsV41ServerTlsCases.CreateCases());
            cases.AddRange(NfsV41DockerInteropCases.CreateCases(SuiteId));
            cases.AddRange(NfsV41DockerInteropCases.CreateKnfsdSelfCheckCases(SuiteId));
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "NFSv4.1 Server (RFC 8881)",
                cases: cases);
        }
    }
}
