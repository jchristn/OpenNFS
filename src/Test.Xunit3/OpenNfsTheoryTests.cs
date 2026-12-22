namespace Test.Xunit3
{
    using System.Threading.Tasks;
    using Test.Shared;
    using Touchstone.Xunit3Adapter;
    using Xunit;

    /// <summary>
    /// Runs each OpenNFS case as its own xUnit v3 theory row, with its tags as traits and its skip reason as a native skip.
    /// </summary>
    public sealed class OpenNfsTheoryTests
    {
        /// <summary>
        /// Gets one theory row per case.
        /// </summary>
        /// <returns>Theory data.</returns>
        public static TheoryData<TouchstoneXunit3Case> Cases()
        {
            return TouchstoneXunit3Cases.From<OpenNfsSuites>();
        }

        /// <summary>
        /// Executes one case.
        /// </summary>
        /// <param name="testCase">The case.</param>
        /// <returns>A task that completes when the case passes.</returns>
        [Theory]
        [MemberData(nameof(Cases))]
        public Task Run(TouchstoneXunit3Case testCase)
        {
            return TouchstoneXunit3.ExecuteAsync(testCase, TestContext.Current.CancellationToken);
        }
    }
}
