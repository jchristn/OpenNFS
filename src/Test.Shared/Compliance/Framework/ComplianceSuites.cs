namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// The compliance suites: one per protocol version (<c>Compliance-NFSv3</c>, <c>Compliance-NFSv4-0</c>,
    /// <c>Compliance-NFSv4-1</c>, <c>Compliance-NFSv4-2</c>, <c>Compliance-MOUNTv3</c>, <c>Compliance-NLMv4</c>,
    /// <c>Compliance-NSMv1</c>, <c>Compliance-RPC</c>, <c>Compliance-RPCSEC-GSS</c>, <c>Compliance-PMAPv2</c>,
    /// <c>Compliance-RPCBINDv3</c>, <c>Compliance-RPCBINDv4</c>, <c>Compliance-RPC-TLS</c>), each holding the wire,
    /// client and XDR cases of that version and its external conformance runs, plus <c>Compliance-Inventory</c>.
    /// </summary>
    internal static class ComplianceSuites
    {
        /// <summary>
        /// Creates every compliance suite with fresh descriptors.
        /// </summary>
        /// <returns>The suites, the inventory guard last.</returns>
        internal static IReadOnlyList<TestSuiteDescriptor> CreateAll()
        {
            List<TestSuiteDescriptor> suites = new List<TestSuiteDescriptor>();
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                ComplianceProtocol protocol = ComplianceProtocols.All[index];
                List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
                cases.AddRange(GetCases(protocol));
                cases.AddRange(ConformanceComplianceCases.Create(protocol));
                suites.Add(new TestSuiteDescriptor(
                    suiteId: ComplianceProtocols.GetSuiteId(protocol),
                    displayName: "Compliance: " + ComplianceProtocols.GetTitle(protocol),
                    cases: cases));
            }

            suites.Add(new TestSuiteDescriptor(
                suiteId: ComplianceProtocols.InventorySuiteId,
                displayName: "Compliance: catalog inventory guard",
                cases: ComplianceInventoryCases.Create()));
            return suites;
        }

        private static IReadOnlyList<TestCaseDescriptor> GetCases(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.OncRpc: return OncRpcComplianceCases.Create();
                case ComplianceProtocol.RpcSecGss: return RpcSecGssComplianceCases.Create();
                case ComplianceProtocol.PortmapV2: return PortmapV2ComplianceCases.Create();
                case ComplianceProtocol.RpcBindV3: return RpcBindV3ComplianceCases.Create();
                case ComplianceProtocol.RpcBindV4: return RpcBindV4ComplianceCases.Create();
                case ComplianceProtocol.RpcTls: return RpcTlsComplianceCases.Create();
                case ComplianceProtocol.MountV3: return MountV3ComplianceCases.Create();
                case ComplianceProtocol.NfsV3: return NfsV3ComplianceCases.Create();
                case ComplianceProtocol.NlmV4: return NlmV4ComplianceCases.Create();
                case ComplianceProtocol.NsmV1: return NsmV1ComplianceCases.Create();
                case ComplianceProtocol.NfsV40: return NfsV40ComplianceCases.Create();
                case ComplianceProtocol.NfsV41: return NfsV41ComplianceCases.Create();
                case ComplianceProtocol.NfsV42: return NfsV42ComplianceCases.Create();
                default: throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Unknown compliance protocol.");
            }
        }
    }
}
