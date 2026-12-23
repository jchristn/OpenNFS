namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Resource bounds (NfsStateLimits, the duplicate request caches) and lease-expiry reclamation for NFSv4.0, NFSv4.1, and
    /// NFSv3: each case drives the server past a bound and checks the protocol error and that other clients are still served.
    /// </summary>
    internal static class HardeningLimitSuites
    {
        private const string SuiteId = "HardeningLimitSuites";

        internal static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(HardeningLimitsV40Cases.CreateCases());
            cases.AddRange(HardeningLimitsV41Cases.CreateCases());
            cases.AddRange(HardeningLimitsCacheCases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: state and cache resource limits",
                cases: cases);
        }
    }
}
