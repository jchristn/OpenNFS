namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for rpcbind version 3 (RFC 1833 Section 2).
    /// </summary>
    internal static class RpcBindV3ComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in specification order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            const ComplianceProtocol P = ComplianceProtocol.RpcBindV3;
            const ComplianceImplementation Yes = ComplianceImplementation.Implemented;
            const ComplianceImplementation No = ComplianceImplementation.NotApplicable;
            string service = RpcBindComplianceEntries.ServiceNote;
            return new List<ComplianceEntry>
            {
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_SET", 1, "RFC 1833 2.2.1", Yes, No,
                    service + " SET returns FALSE when a mapping exists for (prog, vers, netid), when r_netid or r_addr is empty or not tcp/udp and an inet universal address, and when the caller is not on the same machine (Section 2.2.2). A client registers nothing."),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_UNSET", 2, "RFC 1833 2.2.1", Yes, No,
                    service + " An empty r_netid removes the mappings of (prog, vers) on every transport; r_addr is ignored. Only same-machine callers may unset; r_owner is not compared with the caller, because the dispatcher has no caller identity beyond its address. A client registers nothing."),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_GETADDR", 3, "RFC 1833 2.2.1", Yes, No,
                    service + " r_netid is inferred from the transport the request came in on (from the arguments only when the dispatcher is given no connection); when the requested version is not registered, the address of another registered version of the program is returned (contrast GETVERSADDR, Section 2.2.2); an empty string means not registered. The OpenNFS client uses port mapper version 2 only."),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_DUMP", 4, "RFC 1833 2.2.1", Yes, No,
                    service + " Lists every mapping as (prog, vers, netid, addr, owner)."),
                RpcBindComplianceEntries.Forwarding(P, "RPCBPROC_CALLIT", 5, "RFC 1833 2.2.1"),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_GETTIME", 6, "RFC 1833 2.2.1", Yes, No,
                    service + " Seconds since 1970-01-01T00:00:00Z."),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_UADDR2TADDR", 7, "RFC 1833 2.2.1", Yes, No,
                    service + " An inet universal address becomes a netbuf holding a 16-byte struct sockaddr_in (family 2, port and address in network order); anything else is GARBAGE_ARGS."),
                RpcBindComplianceEntries.Procedure(P, "RPCBPROC_TADDR2UADDR", 8, "RFC 1833 2.2.1", Yes, No,
                    service + " The inverse of UADDR2TADDR."),
            };
        }
    }
}
