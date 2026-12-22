namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// READ, WRITE, READDIR and READDIRPLUS held to the advertised maximums and to the client's counts, for NFSv3,
    /// NFSv4.0 and NFSv4.1 (RFC 1813 Section 3.3, RFC 7530 Section 16, RFC 8881 Section 18 and Section 2.10.6.4).
    /// </summary>
    internal static class HardeningIoLimitSuites
    {
        internal const string SuiteId = "HardeningIoLimitSuites";

        internal static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(HardeningIoLimitV3Cases.CreateCases());
            cases.AddRange(HardeningIoLimitV40Cases.CreateCases());
            cases.AddRange(HardeningIoLimitV41Cases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: READ, WRITE and READDIR size limits",
                cases: cases);
        }

        internal static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }
    }
}
