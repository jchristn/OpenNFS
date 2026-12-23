namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// XDR round-trip cases for the NLM v4 arguments and results (RFC 1813 6.1 and 6.2, RFC 4506).
    /// </summary>
    internal static class NlmV4XdrCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NlmV4;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Xdr(Protocol, "NullRoundTrip", "RFC 1813 6.2: NLM NULL takes and returns void", new[] { "NULL" }, NullAsync),
                ComplianceCases.Xdr(Protocol, "TestArgumentsAndResultsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_testargs and both arms of nlm4_testres round-trip (TEST, TEST_MSG, TEST_RES, GRANTED, GRANTED_MSG)", new[] { "TEST", "TEST_MSG", "TEST_RES", "GRANTED", "GRANTED_MSG" }, TestAsync),
                ComplianceCases.Xdr(Protocol, "LockArgumentsAndResultsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_lockargs and nlm4_res round-trip (LOCK, LOCK_MSG, LOCK_RES, NM_LOCK)", new[] { "LOCK", "LOCK_MSG", "LOCK_RES", "NM_LOCK" }, LockAsync),
                ComplianceCases.Xdr(Protocol, "CancelArgumentsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_cancargs and nlm4_res round-trip (CANCEL, CANCEL_MSG, CANCEL_RES)", new[] { "CANCEL", "CANCEL_MSG", "CANCEL_RES" }, CancelAsync),
                ComplianceCases.Xdr(Protocol, "UnlockArgumentsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_unlockargs and nlm4_res round-trip (UNLOCK, UNLOCK_MSG, UNLOCK_RES, GRANTED_RES)", new[] { "UNLOCK", "UNLOCK_MSG", "UNLOCK_RES", "GRANTED_RES" }, UnlockAsync),
                ComplianceCases.Xdr(Protocol, "ShareArgumentsAndResultsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_shareargs and nlm4_shareres round-trip (SHARE, UNSHARE)", new[] { "SHARE", "UNSHARE" }, ShareAsync),
                ComplianceCases.Xdr(Protocol, "FreeAllArgumentsRoundTrip", "RFC 1813 6.1 and RFC 4506: nlm4_notify round-trips (FREE_ALL)", new[] { "FREE_ALL" }, FreeAllAsync),
            };
        }

        private static nlm4_lock SampleLock()
        {
            return NlmV4Wire.Lock(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, 9, 0x100000000UL, ulong.MaxValue);
        }

        private static nlm4_res SampleResult(nlm4_stats status)
        {
            return new nlm4_res { cookie = NlmV4Wire.Net(new byte[] { 0xAA, 0xBB }), stat = new nlm4_stat { stat = status } };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.CheckVoid("NLM NULL");
            return Task.CompletedTask;
        }

        private static Task TestAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("nlm4_testargs", new nlm4_testargs { cookie = NlmV4Wire.Net(new byte[] { 1 }), exclusive = true, alock = SampleLock() }, static (v, w) => v.WriteTo(w), nlm4_testargs.ReadFrom);
            nlm4_testres denied = new nlm4_testres
            {
                cookie = NlmV4Wire.Net(new byte[] { 1 }),
                test_stat = new nlm4_testrply
                {
                    stat = nlm4_stats.NLM4_DENIED,
                    holder = new nlm4_holder { exclusive = true, svid = new int32 { Value = 42 }, oh = NlmV4Wire.Net(new byte[] { 3, 4 }), l_offset = new uint64 { Value = 5 }, l_len = new uint64 { Value = 6 } },
                },
            };
            XdrRoundTrip.Check("nlm4_testres denied", denied, static (v, w) => v.WriteTo(w), nlm4_testres.ReadFrom);
            XdrRoundTrip.Check("nlm4_testres granted", new nlm4_testres { cookie = NlmV4Wire.Net(new byte[] { 1 }), test_stat = new nlm4_testrply { stat = nlm4_stats.NLM4_GRANTED } }, static (v, w) => v.WriteTo(w), nlm4_testres.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task LockAsync(CancellationToken cancellationToken)
        {
            nlm4_lockargs arguments = new nlm4_lockargs { cookie = NlmV4Wire.Net(new byte[] { 2 }), block = true, exclusive = false, alock = SampleLock(), reclaim = true, state = new int32 { Value = 7 } };
            XdrRoundTrip.Check("nlm4_lockargs", arguments, static (v, w) => v.WriteTo(w), nlm4_lockargs.ReadFrom);
            XdrRoundTrip.Check("nlm4_res blocked", SampleResult(nlm4_stats.NLM4_BLOCKED), static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task CancelAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("nlm4_cancargs", new nlm4_cancargs { cookie = NlmV4Wire.Net(new byte[] { 3 }), block = true, exclusive = true, alock = SampleLock() }, static (v, w) => v.WriteTo(w), nlm4_cancargs.ReadFrom);
            XdrRoundTrip.Check("nlm4_res denied", SampleResult(nlm4_stats.NLM4_DENIED), static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task UnlockAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("nlm4_unlockargs", new nlm4_unlockargs { cookie = NlmV4Wire.Net(new byte[] { 4 }), alock = SampleLock() }, static (v, w) => v.WriteTo(w), nlm4_unlockargs.ReadFrom);
            XdrRoundTrip.Check("nlm4_res granted", SampleResult(nlm4_stats.NLM4_GRANTED), static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task ShareAsync(CancellationToken cancellationToken)
        {
            nlm4_shareargs arguments = new nlm4_shareargs
            {
                cookie = NlmV4Wire.Net(new byte[] { 5 }),
                share = new nlm4_share { caller_name = "host", fh = NlmV4Wire.Net(new byte[] { 1, 2 }), oh = NlmV4Wire.Net(new byte[] { 3 }), mode = fsh4_mode.fsm_DW, access = fsh4_access.fsa_RW },
                reclaim = false,
            };
            XdrRoundTrip.Check("nlm4_shareargs", arguments, static (v, w) => v.WriteTo(w), nlm4_shareargs.ReadFrom);
            XdrRoundTrip.Check("nlm4_shareres", new nlm4_shareres { cookie = NlmV4Wire.Net(new byte[] { 5 }), stat = nlm4_stats.NLM4_DENIED, sequence = new int32 { Value = -1 } }, static (v, w) => v.WriteTo(w), nlm4_shareres.ReadFrom);
            return Task.CompletedTask;
        }

        private static Task FreeAllAsync(CancellationToken cancellationToken)
        {
            XdrRoundTrip.Check("nlm4_notify", new nlm4_notify { name = "rebooted-host", state = new int32 { Value = 11 } }, static (v, w) => v.WriteTo(w), nlm4_notify.ReadFrom);
            return Task.CompletedTask;
        }
    }
}
