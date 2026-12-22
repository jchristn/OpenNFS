namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Touchstone suite for the default host: the built-in <c>LocalNfsFileSystem</c> with the intrinsic and durable filehandle providers.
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
            cases.AddRange(DurableFileHandleCases.CreateCases());
            cases.AddRange(DurableFileHandleV3Cases.CreateCases());
            cases.AddRange(DurableFileHandleV40Cases.CreateCases());
            cases.AddRange(DurableFileHandleV41Cases.CreateCases());
            cases.AddRange(RetainedOpenFileV40Cases.CreateCases());
            cases.AddRange(RetainedOpenFileV41Cases.CreateCases());
            cases.AddRange(RetainedOpenFileNlmCases.CreateCases());
            cases.AddRange(RetainedFileStateCases.CreateCases());
            cases.AddRange(LocalFileSystemInteropCases.CreateCases());
            cases.AddRange(LocalFileSystemRestartInteropCases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "LocalNfsFileSystem, Intrinsic and Durable Filehandles",
                cases: cases);
        }
    }
}
