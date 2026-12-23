namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// XDR round-trip cases for the NSM v1 arguments and results (X/Open XNFS Chapter 11, RFC 4506).
    /// </summary>
    internal static class NsmV1XdrCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NsmV1;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Xdr(Protocol, "VoidProceduresRoundTrip", "X/Open XNFS 11: SM_NULL and SM_SIMU_CRASH take and return void", new[] { "SM_NULL", "SM_SIMU_CRASH" }, VoidAsync),
                ComplianceCases.Xdr(Protocol, "StatRoundTrip", "X/Open XNFS 11 and RFC 4506: sm_name and sm_stat_res round-trip (SM_STAT)", new[] { "SM_STAT" }, StatAsync),
                ComplianceCases.Xdr(Protocol, "MonitorRoundTrip", "X/Open XNFS 11 and RFC 4506: mon with its 16-byte priv and sm_stat_res round-trip (SM_MON)", new[] { "SM_MON" }, MonitorAsync),
                ComplianceCases.Xdr(Protocol, "UnmonitorRoundTrip", "X/Open XNFS 11 and RFC 4506: mon_id, my_id and sm_stat round-trip (SM_UNMON, SM_UNMON_ALL)", new[] { "SM_UNMON", "SM_UNMON_ALL" }, UnmonitorAsync),
                ComplianceCases.Xdr(Protocol, "NotifyRoundTrip", "X/Open XNFS 11 and RFC 4506: stat_chge round-trips (SM_NOTIFY)", new[] { "SM_NOTIFY" }, NotifyAsync),
            };
        }

        private static my_id Me()
        {
            return new my_id { my_name = "host", my_prog = 100021, my_vers = 4, my_proc = 16 };
        }

        private static Task VoidAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.CheckVoid("SM_NULL");
            XdrRoundTrip.CheckVoid("SM_SIMU_CRASH");
            return Task.CompletedTask;
        }

        private static Task StatAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("sm_name", new sm_name { mon_name = "peer" }, static (v, w) => v.WriteTo(w), sm_name.ReadFrom);
            XdrRoundTrip.Check("sm_stat_res", new sm_stat_res { res_stat = res.STAT_FAIL, state = -3 }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task MonitorAsync(CancellationToken cancellationToken)
        {
            byte[] priv = new byte[16];
            for (int index = 0; index < priv.Length; index++)
            {
                priv[index] = (byte)(index + 1);
            }

            XdrRoundTrip.Check("mon", new mon { mon_id = new mon_id { mon_name = "peer", my_id = Me() }, priv = priv }, static (v, w) => v.WriteTo(w), mon.ReadFrom);
            XdrRoundTrip.Check("sm_stat_res", new sm_stat_res { res_stat = res.STAT_SUCC, state = 5 }, static (v, w) => v.WriteTo(w), sm_stat_res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task UnmonitorAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("mon_id", new mon_id { mon_name = "peer", my_id = Me() }, static (v, w) => v.WriteTo(w), mon_id.ReadFrom);
            XdrRoundTrip.Check("my_id", Me(), static (v, w) => v.WriteTo(w), my_id.ReadFrom);
            XdrRoundTrip.Check("sm_stat", new sm_stat { state = 7 }, static (v, w) => v.WriteTo(w), sm_stat.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task NotifyAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("stat_chge", new stat_chge { mon_name = "peer", state = 9 }, static (v, w) => v.WriteTo(w), stat_chge.ReadFrom);
            return Task.CompletedTask;
        }
    }
}
