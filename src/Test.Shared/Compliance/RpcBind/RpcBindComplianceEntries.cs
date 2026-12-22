namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Builds the procedure entries the port mapper and rpcbind catalogs share (RFC 1833).
    /// </summary>
    internal static class RpcBindComplianceEntries
    {
        internal const string ServiceNote = "Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself.";

        internal const string ForwardingNote = "Indirect calls need a transport from the binder to the local service, which RpcBindService does not have, so the procedure is answered with PROC_UNAVAIL (RFC 5531 Section 9) and no call is forwarded.";

        internal static ComplianceEntry Procedure(
            ComplianceProtocol protocol,
            string name,
            uint number,
            string specification,
            ComplianceImplementation server,
            ComplianceImplementation client,
            string notes,
            IReadOnlyList<string>? existing = null)
        {
            return new ComplianceEntry(
                protocol,
                ComplianceEntryKind.Procedure,
                name,
                number,
                ComplianceRequirement.Required,
                specification,
                null,
                server,
                client,
                existingCases: existing,
                notes: notes);
        }

        internal static ComplianceEntry Forwarding(ComplianceProtocol protocol, string name, uint number, string specification)
        {
            return new ComplianceEntry(
                protocol,
                ComplianceEntryKind.Procedure,
                name,
                number,
                ComplianceRequirement.Required,
                specification,
                null,
                ComplianceImplementation.Declined,
                ComplianceImplementation.NotApplicable,
                declinedError: "PROC_UNAVAIL",
                notes: ForwardingNote);
        }
    }
}
