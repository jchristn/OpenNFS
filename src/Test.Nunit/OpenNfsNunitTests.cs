namespace Test.Nunit
{
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using Test.Shared;
    using Touchstone.Core;
    using Touchstone.NunitAdapter;

    /// <summary>
    /// Runs each OpenNFS case as its own NUnit test, with its tags as categories and its skip reason as a native ignore.
    /// </summary>
    [TestFixture]
    public sealed class OpenNfsNunitTests
    {
        /// <summary>
        /// Gets one entry per case.
        /// </summary>
        /// <returns>Test case data.</returns>
        public static IEnumerable<TestCaseData> Cases()
        {
            return TouchstoneNunitCases.From(OpenNfsSuites.All);
        }

        /// <summary>
        /// Executes one case.
        /// </summary>
        /// <param name="testCase">The case.</param>
        /// <returns>A task that completes when the case passes.</returns>
        [TestCaseSource(nameof(Cases))]
        public Task Run(TestCaseDescriptor testCase)
        {
            return TouchstoneNunit.ExecuteAsync(testCase, null, null, TestContext.CurrentContext.CancellationToken);
        }
    }
}
