namespace Test.Shared
{
    using System.Collections.Generic;
    using Test.Shared.Compliance;
    using Touchstone.Core;

    /// <summary>
    /// Provides the shared Touchstone suite catalog for every OpenNFS test runner.
    /// The xUnit v3 adapter creates this type by its public parameterless constructor to rebuild cases.
    /// </summary>
    public sealed class OpenNfsSuites : ITestSuiteProvider
    {
        /// <summary>
        /// Initializes a new suite provider. The instance holds no state; <see cref="Suites"/> returns <see cref="All"/>.
        /// </summary>
        public OpenNfsSuites()
        {
        }

        /// <summary>
        /// Gets every shared Touchstone suite currently defined for OpenNFS, with fresh descriptors on each access.
        /// </summary>
        public static IReadOnlyList<TestSuiteDescriptor> All
        {
            get
            {
                List<TestSuiteDescriptor> suites = new List<TestSuiteDescriptor>
                {
                    ReleaseReadinessSuites.Create(),
                    GeneratorSuites.RpcXdrSuites(),
                    RpcTransportSuites.Create(),
                    RpcBindSuites.Create(),
                    SecuritySuites.Create(),
                    IdMapSuites.Create(),
                    ReplaySuites.Create(),
                    FailureSuites.Create(),
                    InteropSuites.Create(),
                    NlmSuites.Create(),
                    NsmSuites.Create(),
                    NfsV40Suites.Create(),
                    NfsV41Suites.Create(),
                    NfsV41ServerSuites.Create(),
                    NfsV42Suites.Create(),
                    ClientV40Suites.Create(),
                    NfsV3FoundationSuites.Create(),
                    MountV3Suites.Create(),
                    ServerSurfaceSuites.Create(),
                    SampleServerSuites.Create(),
                    ClientSurfaceSuites.Create(),
                    ClientRawSuites.Create(),
                    ClientGroupedSuites.Create(),
                    MountSessionSuites.Create(),
                    InteropMountSessionSuites.Create(),
                    TelemetrySuites.Create(),
                    NfsSeamSuites.Create(),
                    ClusterStateSuites.Create(),
                    StatusMonitorSuites.Create(),
                    HostHooksSuites.Create(),
                    StateRevocationSuites.Create(),
                    ProxyProtocolSuites.Create(),
                    DelegationSuites.Create(),
                    NfsV40SeqidSuites.Create(),
                    ServerIdentitySuites.Create(),
                    SinglePortSuites.Create(),
                    RpcTlsSuites.Create(),
                    TransportInteropSuites.Create(),
                    LocalFileSystemSuites.Create(),
                    HardeningRpcSuites.Create(),
                    HardeningDecodeSuites.Create(),
                    HardeningStressSuites.Create(),
                    HardeningProcessHygieneSuites.Create(),
                    HardeningClientRobustnessSuites.Create(),
                    HardeningConfineSuites.Create(),
                    HardeningV42Suites.Create(),
                    HardeningGssSuites.Create(),
                    KerberosAcceptorSuites.Create(),
                    HardeningLimitSuites.Create(),
                    HardeningIoLimitSuites.Create()
                };

                suites.AddRange(ComplianceSuites.CreateAll());
                return suites;
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<TestSuiteDescriptor> Suites
        {
            get
            {
                return All;
            }
        }
    }
}
