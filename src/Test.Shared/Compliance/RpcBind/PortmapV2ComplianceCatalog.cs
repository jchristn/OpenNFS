namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for port mapper version 2 (RFC 1833 Section 3).
    /// </summary>
    internal static class PortmapV2ComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            const ComplianceProtocol P = ComplianceProtocol.PortmapV2;
            const ComplianceImplementation Yes = ComplianceImplementation.Implemented;
            const ComplianceImplementation No = ComplianceImplementation.NotApplicable;
            string service = RpcBindComplianceEntries.ServiceNote;
            return new List<ComplianceEntry>
            {
                RpcBindComplianceEntries.Procedure(P, "PMAPPROC_NULL", 0, "RFC 1833 3.2", Yes, No,
                    service + " The OpenNFS client never pings the port mapper."),
                RpcBindComplianceEntries.Procedure(P, "PMAPPROC_SET", 1, "RFC 1833 3.2", Yes, No,
                    service + " SET returns FALSE when a mapping exists for (prog, vers, prot), when prot is neither IPPROTO_TCP nor IPPROTO_UDP, and when the caller is not on the same machine. A client registers nothing."),
                RpcBindComplianceEntries.Procedure(P, "PMAPPROC_UNSET", 2, "RFC 1833 3.2", Yes, No,
                    service + " The prot and port fields are ignored: every mapping of (prog, vers) is removed. A client registers nothing."),
                RpcBindComplianceEntries.Procedure(P, "PMAPPROC_GETPORT", 3, "RFC 1833 3.2", Yes, Yes,
                    service + " Port 0 means not registered; the port field of the argument is ignored. OpenNfsClient asks GETPORT for MOUNT and NFS when portmapper discovery is on.",
                    new[] { "RpcBindSuites.RegisterLookupUnregister", "MountSessionSuites.PortmapperDiscoveryFindsMountAndNfsPorts", "MountSessionSuites.PortmapperDiscoveryZeroPortFallsBack", "InteropMountSessionSuites.PortmapperDiscoveryFindsLinuxKnfsdMountd" }),
                RpcBindComplianceEntries.Procedure(P, "PMAPPROC_DUMP", 4, "RFC 1833 3.2", Yes, No,
                    service + " Lists every mapping as (prog, vers, prot, port)."),
                RpcBindComplianceEntries.Forwarding(P, "PMAPPROC_CALLIT", 5, "RFC 1833 3.2"),
            };
        }
    }
}
