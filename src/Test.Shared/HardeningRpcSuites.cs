namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Hostile input and resource limits at the ONC RPC layer: record marking (RFC 5531 Section 11), call-header rejections
    /// (RFC 5531 Sections 8.2 and 9, RFC 9289 Section 4.1), per-connection limits, the connection limit, and seeded fuzzing
    /// of the record and header decoders. Set OPENNFS_FUZZ_ITERATIONS for long fuzz runs.
    /// </summary>
    internal static class HardeningRpcSuites
    {
        private const string SuiteId = "HardeningRpcSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: RPC record marking, call headers, transport limits, and fuzzing",
                cases: new List<TestCaseDescriptor>
                {
                    Case("BadRpcVersionGetsRpcMismatch", "RFC 5531 Section 9: rpcvers other than 2 gets MSG_DENIED RPC_MISMATCH 2..2 on every listener, and the connection stays usable", HardeningRpcHeaderCases.BadRpcVersionGetsRpcMismatchAsync),
                    Case("UnknownProgramGetsProgUnavail", "RFC 5531 Section 9: an unknown program gets PROG_UNAVAIL on every listener", HardeningRpcHeaderCases.UnknownProgramGetsProgUnavailAsync),
                    Case("UnsupportedVersionGetsProgMismatch", "RFC 5531 Section 9: an unsupported version gets PROG_MISMATCH with a range holding the supported version", HardeningRpcHeaderCases.UnsupportedVersionGetsProgMismatchAsync),
                    Case("UnknownProcedureGetsProcUnavail", "RFC 5531 Section 9: an unknown procedure gets PROC_UNAVAIL on every listener", HardeningRpcHeaderCases.UnknownProcedureGetsProcUnavailAsync),
                    Case("OversizedOrTruncatedCredentialGetsAuthBadCred", "RFC 5531 Sections 8.2 and 9: a credential over 400 bytes or past the end of the record gets AUTH_ERROR AUTH_BADCRED", HardeningRpcHeaderCases.OversizedOrTruncatedCredentialGetsAuthBadCredAsync),
                    Case("OversizedVerifierGetsAuthBadVerf", "RFC 5531 Sections 8.2 and 9: a verifier over 400 bytes or past the end of the record gets AUTH_ERROR AUTH_BADVERF", HardeningRpcHeaderCases.OversizedVerifierGetsAuthBadVerfAsync),
                    Case("MalformedAuthSysGetsAuthBadCred", "RFC 5531 Appendix A: an AUTH_SYS body with a machine name over 255 bytes, more than 16 gids, or cut short gets AUTH_BADCRED", HardeningRpcHeaderCases.MalformedAuthSysGetsAuthBadCredAsync),
                    Case("AuthTlsOutsideProbeGetsAuthBadCred", "RFC 9289 Section 4.1: AUTH_TLS on a procedure other than NULL gets AUTH_BADCRED; the probe without TLS gets no STARTTLS verifier", HardeningRpcHeaderCases.AuthTlsOutsideProbeGetsAuthBadCredAsync),
                    Case("HugeFragmentLengthClosesWithoutAllocating", "RFC 5531 Section 11: fragment headers declaring 1 GiB and 2 GiB close the connection before any buffer is sized by it, and every listener keeps serving", HardeningRpcTransportCases.HugeFragmentLengthClosesWithoutAllocatingAsync),
                    Case("FragmentsSummingPastLimitClose", "RpcServerLimits.MaximumRecordLength: non-last fragments whose sum passes the limit close the connection", HardeningRpcTransportCases.FragmentsSummingPastLimitCloseAsync),
                    Case("ZeroLengthAndTinyFragmentsAreReassembled", "RFC 5531 Section 11: zero-length fragments and one-byte fragments are reassembled into the call", HardeningRpcTransportCases.ZeroLengthAndTinyFragmentsAreReassembledAsync),
                    Case("RecordWithoutLastFragmentTimesOut", "RpcServerLimits.RecordTimeout: a record that never gets its last fragment is closed at the record timeout even while the peer keeps sending", HardeningRpcTransportCases.RecordWithoutLastFragmentTimesOutAsync),
                    Case("IdleConnectionIsClosed", "RpcServerLimits.IdleTimeout: an idle connection is closed; NFSv4.1 and NFSv4.2 keep theirs for at least four leases", HardeningRpcTransportCases.IdleConnectionIsClosedAsync),
                    Case("PipelinedCallsAreAnsweredInOrder", "500 pipelined calls on one connection are answered in order; a connection has one request in progress at a time", HardeningRpcTransportCases.PipelinedCallsAreAnsweredInOrderAsync),
                    Case("ConnectionLimitIsEnforcedAcrossListeners", "OpenNfsServerSettings.MaximumConnections: connections past the limit on any listener are closed at once, and a closed connection frees its slot", HardeningRpcTransportCases.ConnectionLimitIsEnforcedAcrossListenersAsync),
                    Case("LimitDefaultsAndRanges", "RpcServerLimits and RpcTransportOptions defaults are the documented ones and out-of-range values throw", HardeningRpcTransportCases.LimitDefaultsAndRangesAsync),
                    Case("SessionListenersFitTheirIoSize", "NFSv4.1 and NFSv4.2 listeners accept records of their I/O size plus overhead even under a smaller server-wide record limit", HardeningRpcTransportCases.SessionListenersFitTheirIoSizeAsync),
                    Case("FuzzHeaderDecoderInProcess", "Seeded fuzz: mutated and random call headers decode, are rejected with a reply, or fail with a decode exception, never another exception", HardeningRpcFuzzCases.FuzzHeaderDecoderInProcessAsync),
                    Case("FuzzRecordMarkingInProcess", "Seeded fuzz: random and inconsistent record marking yields records or a decode, limit, or end-of-stream error, with allocation bounded by the bytes received", HardeningRpcFuzzCases.FuzzRecordMarkingInProcessAsync),
                    Case("FuzzCallHeadersOverTcp", "Seeded fuzz over TCP on every listener: mutated call headers get a reply or a close, never SYSTEM_ERR or a hang, and no connection slot leaks", HardeningRpcFuzzCases.FuzzCallHeadersOverTcpAsync),
                    Case("FuzzRecordMarkingOverTcp", "Seeded fuzz over TCP on every listener: random fragmentation of calls gets a reply or a close, never SYSTEM_ERR or a hang", HardeningRpcFuzzCases.FuzzRecordMarkingOverTcpAsync),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: execute);
        }
    }
}
