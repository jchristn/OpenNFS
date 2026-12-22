namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// RPCSEC_GSS version 1 (RFC 2203) end to end on every listener with a deterministic test mechanism: context creation,
    /// DATA under none, integrity and privacy for MOUNT, NFSv3 and NFSv4.0, 4.1, 4.2, the sequence window and replay
    /// discard, DESTROY, damaged bodies, mechanism failures, and the Kerberos V5 entries in MNT and SECINFO. Every reply
    /// verifier and body is checked by a client written independently of the server code. One Docker case mounts the server
    /// from the Linux kernel client with real Kerberos.
    /// </summary>
    internal static class HardeningGssSuites
    {
        private const string SuiteId = "HardeningGssSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: RPCSEC_GSS end to end (RFC 2203)",
                cases: new List<TestCaseDescriptor>
                {
                    Case("ContextCreationOnEveryListener", "RFC 2203 Section 5.2: one- and two-round creation on every listener; the completing reply carries MIC(seq_window) and DATA replies MIC(seq_num)", HardeningGssCreationCases.ContextCreationOnEveryListenerAsync),
                    Case("FailedCreationReturnsNullHandle", "RFC 2203 Section 5.2.3.1: a failed INIT or CONTINUE_INIT returns the major status with a NULL handle and token, and keeps no context", HardeningGssCreationCases.FailedCreationReturnsNullHandleAsync),
                    Case("MalformedCreationIsRejected", "RFC 2203 Sections 5.2.2 and 5.2.3.2: bad handles, procedures, verifiers, versions and init arguments are rejected", HardeningGssCreationCases.MalformedCreationIsRejectedAsync),
                    Case("WithoutMechanismGssIsRefusedAndNotAdvertised", "Without a mechanism RPCSEC_GSS gets AUTH_TOOWEAK on every listener and MNT and SECINFO offer only AUTH_NONE and AUTH_SYS", HardeningGssCreationCases.WithoutMechanismGssIsRefusedAndNotAdvertisedAsync),
                    Case("OptionsDefaultsRangesAndWindow", "RpcSecGssServerOptions defaults 128 and 4096, ranges enforced, and seq_window reports the configured window", HardeningGssCreationCases.OptionsDefaultsRangesAndWindowAsync),
                    Case("NfsV3WorkUnderEachService", "RFC 2623: MNT offers krb5p, krb5i, krb5; NFSv3 GETATTR, LOOKUP, CREATE, WRITE, READ under none, integrity and privacy", HardeningGssDataCases.NfsV3WorkUnderEachServiceAsync),
                    Case("NfsV40WorkUnderEachService", "RFC 7530 Section 3.2.1: NFSv4.0 LOOKUP, READ and SECINFO under each service; SECINFO lists the Kerberos V5 triples", HardeningGssDataCases.NfsV40WorkUnderEachServiceAsync),
                    Case("NfsV41AndV42WorkUnderEachService", "RFC 8881 Section 2.2.1.1: NFSv4.1 and 4.2 EXCHANGE_ID, CREATE_SESSION, SEQUENCE, SECINFO_NO_NAME, READ under each service", HardeningGssDataCases.NfsV41AndV42WorkUnderEachServiceAsync),
                    Case("SinglePortWorkUnderEachService", "The single NFS port routes unwrapped RPCSEC_GSS calls for NFSv3 and NFSv4.0, 4.1, 4.2 under each service", HardeningGssDataCases.SinglePortWorkUnderEachServiceAsync),
                    Case("CallerPrincipalReachesFileSystem", "The authenticated principal and service reach NfsCallerContext as GssPrincipal and GssService for NFSv3, NFSv4.0 and NFSv4.1", HardeningGssDataCases.CallerPrincipalReachesFileSystemAsync),
                    Case("ConcurrentContexts", "Eight contexts on eight connections run privacy-protected NFSv3 READs at once", HardeningGssDataCases.ConcurrentContextsAsync),
                    Case("ReplayIsDiscardedOnEveryListener", "RFC 2203 Section 5.3.3.1: a replayed sequence number gets no reply on every listener; unseen numbers inside the window are answered", HardeningGssWindowCases.ReplayIsDiscardedOnEveryListenerAsync),
                    Case("BelowWindowIsDiscarded", "RFC 2203 Section 5.3.3.1: a sequence number below the window gets no reply, for the default window and a configured one", HardeningGssWindowCases.BelowWindowIsDiscardedAsync),
                    Case("BadHeaderChecksumGetsCredProblem", "RFC 2203 Section 5.3.3.3: a bad or missing header checksum gets RPCSEC_GSS_CREDPROBLEM and does not use up the sequence number", HardeningGssWindowCases.BadHeaderChecksumGetsCredProblemAsync),
                    Case("UnknownPendingAndExhaustedContexts", "RFC 2203 Section 5.3.3.3: unknown or pending contexts get RPCSEC_GSS_CREDPROBLEM, a sequence number past MAXSEQ RPCSEC_GSS_CTXPROBLEM", HardeningGssWindowCases.UnknownPendingAndExhaustedContextsAsync),
                    Case("DestroyRemovesContext", "RFC 2203 Section 5.4: DESTROY on every listener is answered with MIC(seq_num) and removes the context; bad DESTROYs leave it", HardeningGssWindowCases.DestroyRemovesContextAsync),
                    Case("ContextLimitEvictsLeastRecentlyUsed", "RpcSecGssServerOptions.MaximumContexts: past the limit the least recently used context is evicted and deleted in the mechanism", HardeningGssWindowCases.ContextLimitEvictsLeastRecentlyUsedAsync),
                    Case("DamagedBodiesGetGarbageArgs", "RFC 2203 Section 5.3.3.1: a body with another sequence number, a bad checksum or a bad wrap token gets GARBAGE_ARGS with a valid verifier", HardeningGssFaultCases.DamagedBodiesGetGarbageArgsAsync),
                    Case("MechanismFailuresWhileSealing", "RFC 2203 Section 5.3.3.4: GSS_GetMIC failing for the verifier gets CTXPROBLEM; failing for results, or GSS_Wrap failing, sends nothing", HardeningGssFaultCases.MechanismFailuresWhileSealingAsync),
                    new TestCaseDescriptor(
                        suiteId: SuiteId,
                        caseId: "LinuxKernelMountsWithEachKerberosFlavor",
                        displayName: "Docker: the Linux kernel client with rpc.gssd and an MIT KDC mounts NFSv3, 4.0 and 4.1 with sec=krb5, krb5i and krb5p and moves data both ways",
                        tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                        skipReason: HardeningGssKerberosLab.SkipReason,
                        executeAsync: HardeningGssKernelCases.LinuxKernelMountsWithEachKerberosFlavorAsync),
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
