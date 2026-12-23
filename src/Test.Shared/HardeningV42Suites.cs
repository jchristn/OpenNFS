namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// The NFSv4.2 listener serves NFSv4.1 plus the NFSv4.2 operations (RFC 7862 Sections 1.2, 13 and 15) on the dedicated
    /// NFSv4.2 port and the single NFS port, with state shared with NFSv4.1 (RFC 8881 Section 2.4).
    /// </summary>
    internal static class HardeningV42Suites
    {
        private const string SuiteId = "HardeningV42Suites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: the NFSv4.2 listener implements every NFSv4.1 REQUIRED operation",
                cases: new List<TestCaseDescriptor>
                {
                    Case("RequiredOperationsOnDedicatedPort", "RFC 7862 1.2, 13 and RFC 8881 17: SECINFO_NO_NAME, GETFH, GETATTR, ACCESS, OPEN, WRITE, COMMIT, READ, LOCK, LOCKT, LOCKU, CREATE, LOOKUPP, SAVEFH, RESTOREFH, RENAME, LINK, READDIR, SETATTR, VERIFY, CLOSE, REMOVE, TEST_STATEID and FREE_STATEID work in minor version 2 on the NFSv4.2 port", HardeningV42ListenerCases.RequiredOperationsOnDedicatedPortAsync),
                    Case("RequiredOperationsOnSinglePort", "RFC 7862 1.2, 13: the NFSv4.1 REQUIRED operations work in minor version 2 on the single NFS port", HardeningV42ListenerCases.RequiredOperationsOnSinglePortAsync),
                    Case("Nfs42OperationsOnDedicatedPort", "RFC 7862 15: ALLOCATE, SEEK, READ_PLUS, DEALLOCATE, IO_ADVISE, COPY and CLONE use open stateids, refuse forged ones, a missing filehandle, a directory and a read-only open; WRITE_SAME and OFFLOAD_STATUS are NFS4ERR_NOTSUPP (NFSv4.2 port)", HardeningV42ListenerCases.Nfs42OperationsOnDedicatedPortAsync),
                    Case("Nfs42OperationsOnSinglePort", "RFC 7862 15: the NFSv4.2 operations with stateid checks on the single NFS port", HardeningV42ListenerCases.Nfs42OperationsOnSinglePortAsync),
                    Case("ClientIdSharedAcrossMinorVersionsOnDedicatedPorts", "RFC 8881 2.4: EXCHANGE_ID in minor version 2 on the NFSv4.2 port returns the minor version 1 client ID, and the open state is shared both ways", HardeningV42ListenerCases.SharedClientIdOnDedicatedPortsAsync),
                    Case("ClientIdSharedAcrossMinorVersionsOnSinglePort", "RFC 8881 2.4: minor versions 1 and 2 on the single NFS port share the client ID and the open state", HardeningV42ListenerCases.SharedClientIdOnSinglePortAsync),
                    Case("SessionLimitsOnDedicatedPort", "RFC 8881 2.10.6.4, 18.46.3: NFS4ERR_REQ_TOO_BIG, NFS4ERR_TOO_MANY_OPS, NFS4ERR_REP_TOO_BIG (READ and READ_PLUS) and NFS4ERR_REP_TOO_BIG_TO_CACHE with its replay, in minor version 2 on the NFSv4.2 port", HardeningV42ListenerCases.SessionLimitsOnDedicatedPortAsync),
                    Case("SessionLimitsOnSinglePort", "RFC 8881 2.10.6.4, 18.46.3: the session request and reply limits in minor version 2 on the single NFS port", HardeningV42ListenerCases.SessionLimitsOnSinglePortAsync),
                    Case("MinorVersionMismatchPerListener", "RFC 8881 16.2.3: the NFSv4.2 port answers minor versions 1 and 3, and the NFSv4.1 port minor version 2, with NFS4ERR_MINOR_VERS_MISMATCH and no results", HardeningV42ListenerCases.MinorVersionMismatchPerListenerAsync),
                    Case("SupportedAttributesPerMinorVersion", "RFC 7862 12.2, RFC 8881 5.8.1.1: minor version 2 supports space_freed, change_attr_type, and clone_blksize with a CLONE host, with truthful values, VERIFY and read-only SETATTR; minor version 1 reports and returns none of them", HardeningV42ListenerCases.SupportedAttributesPerMinorVersionAsync),
                    Case("OperationsOutsideTheMinorVersion", "RFC 8881 15.1.3.4: operation 72 is OP_ILLEGAL with NFS4ERR_OP_ILLEGAL; RENEW (MUST NOT implement) and LAYOUTSTATS (pNFS) are NFS4ERR_NOTSUPP", HardeningV42ListenerCases.OperationsOutsideTheMinorVersionAsync),
                    Case("PublicHostServesRequiredOperations", "OpenNfsTcpNfs42ServerHost.Start (unchanged signature) serves OPEN, WRITE, READ, GETATTR and CLOSE in minor version 2", HardeningV42ListenerCases.PublicHostServesRequiredOperationsAsync),
                    DockerCase("LinuxKernelClientVers42WorkloadOnDedicatedPort", "Linux kernel client mounts the NFSv4.2 port with vers=4.2 and runs the NFSv4.1 workload plus fallocate, SEEK_DATA/SEEK_HOLE and copy_file_range (server-side COPY)", HardeningV42DockerCases.LinuxWorkloadOnDedicatedPortAsync),
                    DockerCase("LinuxKernelClientVers42WorkloadOnSinglePort", "Linux kernel client mounts the single NFS port with vers=4.2 and runs the same workload", HardeningV42DockerCases.LinuxWorkloadOnSinglePortAsync),
                    DockerCase("PynfsMinorVersion2", "pynfs nfs4.1/testserver.py --minorversion=2 against the NFSv4.2 port with no failures outside scripts/interop/pynfs/nfs42-expected-failures.txt", HardeningV42DockerCases.PynfsMinorVersion2Async),
                });
        }

        private static TestCaseDescriptor DockerCase(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                skipReason: HardeningV42DockerCases.SkipReason,
                executeAsync: execute);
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
