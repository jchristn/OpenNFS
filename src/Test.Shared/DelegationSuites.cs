namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Delegation cases with real clients: the Linux kernel NFSv4.1 client in Docker.
    /// </summary>
    public static class DelegationSuites
    {
        /// <summary>
        /// Creates the suite.
        /// </summary>
        /// <returns>The suite.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(DelegationLinuxInteropCases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: "DelegationSuites",
                displayName: "Delegations with real clients",
                cases: cases);
        }
    }
}
