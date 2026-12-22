namespace Test.Shared
{
    using System.Collections.Generic;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Storage-seam suites: caller context on host requests, opaque host identity, and host-paged directory reads.
    /// </summary>
    internal static class NfsSeamSuites
    {
        internal static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(NfsSeamCallerCases.CreateCases());
            cases.AddRange(NfsSeamIdentityCases.CreateCases());
            cases.AddRange(NfsSeamPagingCases.CreateCases());
            cases.AddRange(NfsSeamLinuxCases.CreateCases(DockerInteropEnvironmentProbe.Current));
            return new TestSuiteDescriptor(
                suiteId: NfsSeamSupport.SuiteId,
                displayName: "Storage seam: caller context, opaque identity, and directory paging",
                cases: cases);
        }
    }
}
