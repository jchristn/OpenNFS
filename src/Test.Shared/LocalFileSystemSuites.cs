namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Touchstone suite for the default host: the built-in <c>LocalNfsFileSystem</c> with the intrinsic filehandle provider.
    /// </summary>
    public static class LocalFileSystemSuites
    {
        /// <summary>
        /// The suite identifier.
        /// </summary>
        public const string SuiteId = "LocalFileSystemSuites";

        /// <summary>
        /// Creates the suite.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(IntrinsicHandleLimitCases.CreateCases());
            cases.AddRange(LocalFileSystemInteropCases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "LocalNfsFileSystem and Intrinsic Filehandles",
                cases: cases);
        }
    }
}
