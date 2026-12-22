namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for rpcbind version 4 (RFC 1833 Section 2), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.RpcBindV4)</c>:
    /// the version 3 procedures plus GETVERSADDR, INDIRECT, GETADDRLIST and GETSTAT.
    /// </summary>
    internal static class RpcBindV4ComplianceCases
    {
        private const uint Version = 4;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcBindV4;
            List<TestCaseDescriptor> cases = RpcBindVersionComplianceCases.Create(p, Version);
            cases.Add(ComplianceCases.Server(p, "GetversaddrRequiresTheExactVersion",
                "RPCBPROC_GETVERSADDR returns the address of the requested version and \"\" when that version is not registered, where GETADDR answers with another version (RFC 1833 2.2.2)",
                new[] { "RPCBPROC_GETVERSADDR", "RPCBPROC_GETADDR" }, GetversaddrAsync));
            cases.Add(ComplianceCases.Server(p, "IndirectIsDeclinedWithProcUnavail",
                "RPCBPROC_INDIRECT is declined with PROC_UNAVAIL and nothing is forwarded (RFC 1833 2.2.2, RFC 5531 9)",
                new[] { "RPCBPROC_INDIRECT" }, cancellationToken => RpcBindVersionComplianceCases.DeclinedAsync(Version, 10), errors: new[] { "RPCBPROC_INDIRECT:PROC_UNAVAIL" }));
            cases.Add(ComplianceCases.Server(p, "GetaddrlistListsEveryTransport",
                "RPCBPROC_GETADDRLIST lists every registered address of (prog, vers) with its netid, semantics, protocol family and protocol, and nothing for an unregistered pair (RFC 1833 2.2.2)",
                new[] { "RPCBPROC_GETADDRLIST" }, GetaddrlistAsync));
            cases.Add(ComplianceCases.Server(p, "GetstatCountsRequestsByVersion",
                "RPCBPROC_GETSTAT reports per-version procedure counts, successful SET and UNSET counts, and per (prog, vers, netid) address lookup successes and failures (RFC 1833 2.2.2)",
                new[] { "RPCBPROC_GETSTAT" }, GetstatAsync));
            cases.Add(ComplianceCases.Xdr(p, "GetversaddrAndGetaddrlistArgumentsRoundTrip",
                "GETVERSADDR and GETADDRLIST take an rpcb; GETVERSADDR returns a string (RFC 1833 2.1)",
                new[] { "RPCBPROC_GETVERSADDR" }, XdrGetversaddrAsync));
            cases.Add(ComplianceCases.Xdr(p, "IndirectArgumentsAndResultRoundTrip",
                "RPCBPROC_INDIRECT takes rpcb_rmtcallargs and returns rpcb_rmtcallres (RFC 1833 2.1)",
                new[] { "RPCBPROC_INDIRECT" }, XdrIndirectAsync));
            cases.Add(ComplianceCases.Xdr(p, "RpcbEntryListRoundTrip",
                "rpcb_entry_list_ptr encodes as optional-data of rpcb_entry (maddr, netid, semantics, protofmly, proto) (RFC 1833 2.1)",
                new[] { "RPCBPROC_GETADDRLIST" }, XdrEntryListAsync));
            cases.Add(ComplianceCases.Xdr(p, "RpcbStatByversRoundTrip",
                "rpcb_stat_byvers is a fixed array of three rpcb_stat, each with a fixed array of 13 procedure counts; any other count does not encode (RFC 1833 2.1)",
                new[] { "RPCBPROC_GETSTAT" }, XdrStatAsync));
            return cases;
        }

        private static Task GetversaddrAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = RpcBindVersionComplianceCases.CreateRegisteredService(Version);
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 9, 100003, 3, "tcp", RpcBindVersionComplianceCases.NfsTcpAddress, "GETVERSADDR (100003, 3)");
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 9, 100003, 3, "tcp", RpcBindVersionComplianceCases.NfsUdpAddress, "GETVERSADDR (100003, 3) over UDP", RpcBindComplianceHarness.LocalUdp);
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 9, 100003, 4, "tcp", string.Empty, "GETVERSADDR (100003, 4), not registered");
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 3, 100003, 4, "tcp", RpcBindVersionComplianceCases.NfsTcpAddress, "GETADDR (100003, 4)");
            return Task.CompletedTask;
        }

        private static Task GetaddrlistAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = RpcBindVersionComplianceCases.CreateRegisteredService(Version);
            IReadOnlyList<rpcb_entry> entries = RpcBindComplianceHarness.Result(
                RpcBindVersionComplianceCases.Call(Version, service, 11, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", string.Empty, string.Empty)),
                RpcBindComplianceHarness.ReadEntryList,
                "RPCBPROC_GETADDRLIST");
            RpcBindComplianceHarness.Require(entries.Count == 2, "GETADDRLIST listed " + entries.Count + " entries, expected 2");
            RpcBindComplianceHarness.Require(
                entries.Any(entry => entry.r_maddr == RpcBindVersionComplianceCases.NfsTcpAddress && entry.r_nc_netid == "tcp" && entry.r_nc_semantics == 3 && entry.r_nc_protofmly == "inet" && entry.r_nc_proto == "tcp"),
                "GETADDRLIST has no tcp entry with NC_TPI_COTS_ORD semantics");
            RpcBindComplianceHarness.Require(
                entries.Any(entry => entry.r_maddr == RpcBindVersionComplianceCases.NfsUdpAddress && entry.r_nc_netid == "udp" && entry.r_nc_semantics == 1 && entry.r_nc_protofmly == "inet" && entry.r_nc_proto == "udp"),
                "GETADDRLIST has no udp entry with NC_TPI_CLTS semantics");
            IReadOnlyList<rpcb_entry> none = RpcBindComplianceHarness.Result(
                RpcBindVersionComplianceCases.Call(Version, service, 11, RpcBindComplianceHarness.EncodeRpcb(100003, 4, "tcp", string.Empty, string.Empty)),
                RpcBindComplianceHarness.ReadEntryList,
                "RPCBPROC_GETADDRLIST of an unregistered version");
            RpcBindComplianceHarness.Require(none.Count == 0, "GETADDRLIST of an unregistered version listed entries");
            return Task.CompletedTask;
        }

        private static Task GetstatAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = RpcBindVersionComplianceCases.CreateRegisteredService(Version);
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 3, 100003, 3, "tcp", RpcBindVersionComplianceCases.NfsTcpAddress, "GETADDR (100003, 3)");
            RpcBindVersionComplianceCases.RequireAddress(Version, service, 3, 100099, 1, "tcp", string.Empty, "GETADDR (100099, 1)");
            RpcBindVersionComplianceCases.RequireBool(Version, service, 2, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "udp", string.Empty, "superuser"), true, "UNSET (100003, 3, udp)");
            RpcBindComplianceHarness.Void(RpcBindComplianceHarness.Call(service, 2, 0, Array.Empty<byte>()), "PMAPPROC_NULL");
            RpcBindComplianceHarness.UInt32(RpcBindComplianceHarness.Call(service, 2, 3, RpcBindComplianceHarness.EncodeMapping(100003, 3, 6, 0)), "PMAPPROC_GETPORT");

            rpcb_stat_byvers statistics = RpcBindComplianceHarness.Result(
                RpcBindVersionComplianceCases.Call(Version, service, 12, Array.Empty<byte>()),
                rpcb_stat_byvers.ReadFrom,
                "RPCBPROC_GETSTAT");
            rpcb_stat[] byVersion = statistics.Value!;
            rpcb_stat version2 = byVersion[0];
            rpcb_stat version4 = byVersion[2];
            int[] counts = version4.info!.Value!;
            RpcBindComplianceHarness.Require(counts[1] == 2 && counts[2] == 1 && counts[3] == 2 && counts[12] == 1, "version 4 procedure counts SET " + counts[1] + " UNSET " + counts[2] + " GETADDR " + counts[3] + " GETSTAT " + counts[12] + ", expected 2, 1, 2 and 1 (this GETSTAT included)");
            RpcBindComplianceHarness.Require(version4.setinfo == 2 && version4.unsetinfo == 1, "version 4 setinfo " + version4.setinfo + " unsetinfo " + version4.unsetinfo + ", expected 2 and 1");
            List<rpcbs_addrlist> addresses = new List<rpcbs_addrlist>();
            for (rpcbs_addrlist? item = version4.addrinfo?.Value; item is not null; item = item.next)
            {
                addresses.Add(item);
            }

            RpcBindComplianceHarness.Require(addresses.Any(item => item.prog == 100003 && item.vers == 3 && item.netid == "tcp" && item.success == 1 && item.failure == 0), "addrinfo lacks one success for (100003, 3, tcp)");
            RpcBindComplianceHarness.Require(addresses.Any(item => item.prog == 100099 && item.vers == 1 && item.netid == "tcp" && item.success == 0 && item.failure == 1), "addrinfo lacks one failure for (100099, 1, tcp)");
            RpcBindComplianceHarness.Require(version2.info!.Value![0] == 1 && version2.info.Value[3] == 1, "version 2 counts NULL " + version2.info.Value[0] + " GETPORT " + version2.info.Value[3] + ", expected 1 and 1");
            RpcBindComplianceHarness.Require(byVersion[1].info!.Value!.All(count => count == 0), "version 3 counts are not all zero");
            RpcBindComplianceHarness.Require(byVersion.All(item => item.rmtinfo?.Value is null), "rmtinfo is not empty although no call is forwarded");
            return Task.CompletedTask;
        }

        private static Task XdrGetversaddrAsync(CancellationToken cancellationToken)
        {
            rpcb value = RpcBindComplianceXdr.RoundTrip("GETVERSADDR rpcb", new rpcb { r_prog = 100003, r_vers = 4, r_netid = "tcp", r_addr = string.Empty, r_owner = string.Empty }, static (writer, item) => item.WriteTo(writer), rpcb.ReadFrom, RpcBindComplianceXdr.Words(100003, 4, 3, 0x74637000, 0, 0));
            RpcBindComplianceHarness.Require(value.r_vers == 4, "rpcb version changed");
            RpcBindComplianceXdr.RoundTrip("GETVERSADDR string", string.Empty, static (writer, item) => writer.WriteString(item), static reader => reader.ReadString(), RpcBindComplianceXdr.Words(0));
            return Task.CompletedTask;
        }

        private static Task XdrIndirectAsync(CancellationToken cancellationToken)
        {
            RpcBindComplianceXdr.RoundTrip("rpcb_rmtcallargs", new rpcb_rmtcallargs { prog = 100005, vers = 3, proc = 5, args = Array.Empty<byte>() }, static (writer, item) => item.WriteTo(writer), rpcb_rmtcallargs.ReadFrom, RpcBindComplianceXdr.Words(100005, 3, 5, 0));
            RpcBindComplianceXdr.RoundTrip("rpcb_rmtcallres", new rpcb_rmtcallres { addr = string.Empty, results = new byte[] { 1, 2, 3, 4 } }, static (writer, item) => item.WriteTo(writer), rpcb_rmtcallres.ReadFrom, RpcBindComplianceXdr.Words(0, 4, 0x01020304));
            return Task.CompletedTask;
        }

        private static Task XdrEntryListAsync(CancellationToken cancellationToken)
        {
            rpcb_entry_list_ptr list = new rpcb_entry_list_ptr
            {
                Value = new rpcb_entry_list
                {
                    rpcb_entry_map = new rpcb_entry { r_maddr = "127.0.0.1.8.1", r_nc_netid = "tcp", r_nc_semantics = 3, r_nc_protofmly = "inet", r_nc_proto = "tcp" },
                },
            };
            rpcb_entry_list_ptr decoded = RpcBindComplianceXdr.RoundTrip("rpcb_entry_list_ptr", list, static (writer, item) => item.WriteTo(writer), rpcb_entry_list_ptr.ReadFrom);
            RpcBindComplianceHarness.Require(decoded.Value?.rpcb_entry_map?.r_nc_semantics == 3 && decoded.Value.rpcb_entry_next is null, "rpcb_entry_list_ptr changed");
            RpcBindComplianceXdr.RoundTrip("empty rpcb_entry_list_ptr", new rpcb_entry_list_ptr(), static (writer, item) => item.WriteTo(writer), rpcb_entry_list_ptr.ReadFrom, RpcBindComplianceXdr.Words(0));
            return Task.CompletedTask;
        }

        private static Task XdrStatAsync(CancellationToken cancellationToken)
        {
            rpcb_stat[] byVersion = new rpcb_stat[3];
            for (int index = 0; index < byVersion.Length; index++)
            {
                byVersion[index] = new rpcb_stat
                {
                    info = new rpcbs_proc { Value = Enumerable.Range(index, 13).ToArray() },
                    setinfo = index,
                    unsetinfo = index + 1,
                    addrinfo = new rpcbs_addrlist_ptr { Value = index == 2 ? new rpcbs_addrlist { prog = 100003, vers = 3, success = 4, failure = 1, netid = "tcp" } : null },
                    rmtinfo = new rpcbs_rmtcalllist_ptr(),
                };
            }

            rpcb_stat_byvers decoded = RpcBindComplianceXdr.RoundTrip("rpcb_stat_byvers", new rpcb_stat_byvers { Value = byVersion }, static (writer, item) => item.WriteTo(writer), rpcb_stat_byvers.ReadFrom);
            RpcBindComplianceHarness.Require(decoded.Value!.Length == 3 && decoded.Value[2].info!.Value![12] == 14 && decoded.Value[2].addrinfo?.Value?.success == 4, "rpcb_stat_byvers fields changed");
            try
            {
                RpcBindComplianceHarness.Encode(new rpcbs_proc { Value = new int[12] }, static (writer, item) => item.WriteTo(writer));
            }
            catch (Exception exception) when (exception is OpenNFS.Rpc.Xdr.XdrDataException || exception is ArgumentException || exception is InvalidOperationException)
            {
                return Task.CompletedTask;
            }

            throw new InvalidOperationException("rpcbs_proc with 12 counts encoded although RPCBSTAT_HIGHPROC is 13.");
        }
    }
}
