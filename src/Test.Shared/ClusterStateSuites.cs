namespace Test.Shared
{
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Touchstone suites for clustered OpenNFS instances sharing an <see cref="OpenNFS.Server.State.INfsStateStore"/>.
    /// </summary>
    public static class ClusterStateSuites
    {
        /// <summary>
        /// Creates the cluster state suite catalog.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.AddRange(ClusterStateStoreCases.CreateCases());
            cases.AddRange(ClusterStateV40Cases.CreateCases());
            cases.AddRange(ClusterStateV41Cases.CreateCases());
            cases.AddRange(ClusterStateV41GraceIoCases.CreateCases());
            cases.AddRange(ClusterStateV42GraceIoCases.CreateCases());
            cases.AddRange(ClusterStateNlmCases.CreateCases());
            cases.AddRange(ClusterStateIdentityCases.CreateCases());
            cases.AddRange(ClusterStateGraceIoCases.CreateCases());
            cases.AddRange(ClusterStateReclaimConflictCases.CreateCases());
            cases.AddRange(ClusterStateInteropCases.CreateCases());
            return new TestSuiteDescriptor(
                suiteId: "ClusterStateSuites",
                displayName: "Cluster State Store",
                cases: cases);
        }
    }
}
