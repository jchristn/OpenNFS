namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// XDR round-trip cases for the MOUNT v3 arguments and results (RFC 1813 5.1 and 5.2, RFC 4506).
    /// </summary>
    internal static class MountV3XdrCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.MountV3;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Xdr(Protocol, "NullRoundTrip", "RFC 1813 5.2.0: MOUNT NULL takes and returns void", new[] { "NULL" }, NullAsync),
                ComplianceCases.Xdr(Protocol, "MntRoundTrip", "RFC 1813 5.2.1 and RFC 4506: dirpath and both arms of mountres3 round-trip", new[] { "MNT" }, MntAsync),
                ComplianceCases.Xdr(Protocol, "DumpRoundTrip", "RFC 1813 5.2.2 and RFC 4506: a two-entry and an empty mountlist round-trip", new[] { "DUMP" }, DumpAsync),
                ComplianceCases.Xdr(Protocol, "UmntRoundTrip", "RFC 1813 5.2.3 and RFC 4506: the UMNT dirpath round-trips", new[] { "UMNT" }, UmntAsync),
                ComplianceCases.Xdr(Protocol, "UmntAllRoundTrip", "RFC 1813 5.2.4: UMNTALL takes and returns void", new[] { "UMNTALL" }, UmntAllAsync),
                ComplianceCases.Xdr(Protocol, "ExportRoundTrip", "RFC 1813 5.2.5 and RFC 4506: an exports list with group lists round-trips", new[] { "EXPORT" }, ExportAsync),
            };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.CheckVoid("MOUNT NULL");
            return Task.CompletedTask;
        }

        private static Task MntAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("dirpath", new dirpath { Value = "/export/sub" }, static (v, w) => v.WriteTo(w), dirpath.ReadFrom);
            mountres3 ok = new mountres3
            {
                fhs_status = mountstat3.MNT3_OK,
                mountinfo = new mountres3_ok { fhandle = new fhandle3 { Value = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 } }, auth_flavors = new[] { 1, 0 } },
            };
            XdrRoundTrip.Check("mountres3 ok", ok, static (v, w) => v.WriteTo(w), mountres3.ReadFrom);
            XdrRoundTrip.Check("mountres3 fail", new mountres3 { fhs_status = mountstat3.MNT3ERR_ACCES }, static (v, w) => v.WriteTo(w), mountres3.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task DumpAsync(CancellationToken cancellationToken)
        {
            mountbody second = new mountbody { ml_hostname = new name { Value = "b" }, ml_directory = new dirpath { Value = "/y" }, ml_next = new mountlist() };
            mountbody first = new mountbody { ml_hostname = new name { Value = "a" }, ml_directory = new dirpath { Value = "/x" }, ml_next = new mountlist { Value = second } };
            XdrRoundTrip.Check("mountlist", new mountlist { Value = first }, static (v, w) => v.WriteTo(w), mountlist.ReadFrom);
            XdrRoundTrip.Check("empty mountlist", new mountlist(), static (v, w) => v.WriteTo(w), mountlist.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task UmntAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("dirpath", new dirpath { Value = "/export" }, static (v, w) => v.WriteTo(w), dirpath.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task UmntAllAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.CheckVoid("MOUNT UMNTALL");
            return Task.CompletedTask;
        }

        private static Task ExportAsync(CancellationToken cancellationToken)
        {
            groups group = new groups { Value = new groupnode { gr_name = new name { Value = "10.0.0.0/8" }, gr_next = new groups() } };
            exportnode second = new exportnode { ex_dir = new dirpath { Value = "/b" }, ex_groups = new groups(), ex_next = new exports() };
            exportnode first = new exportnode { ex_dir = new dirpath { Value = "/a" }, ex_groups = group, ex_next = new exports { Value = second } };
            XdrRoundTrip.Check("exports", new exports { Value = first }, static (v, w) => v.WriteTo(w), exports.ReadFrom);
            XdrRoundTrip.Check("empty exports", new exports(), static (v, w) => v.WriteTo(w), exports.ReadFrom);
            return Task.CompletedTask;
        }
    }
}
