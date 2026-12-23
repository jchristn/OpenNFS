namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Data integrity and stress against the Linux kernel NFS client in privileged Docker containers: xfstests fsx and
    /// fsstress at vers=3, 4.0, 4.1 and 4.2; several clients sharing files; and a server killed mid-I/O and restarted.
    /// Each workload runs for <c>OPENNFS_STRESS_SECONDS</c> (default 15). After every run the server must hold no state,
    /// retained file or descriptor. The cases skip when Docker or privileged containers are unavailable.
    /// </summary>
    internal static class HardeningStressSuites
    {
        internal const string SuiteId = "HardeningStressSuites";

        private static readonly string[] _Versions = new[] { "3", "4.0", "4.1", "4.2" };

        internal static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            for (int index = 0; index < _Versions.Length; index++)
            {
                string version = _Versions[index];
                string compact = version.Replace(".", string.Empty, StringComparison.Ordinal);
                string skipReason = version == "4.2" ? HardeningStressEnvironment.V42SkipReason : HardeningStressEnvironment.SkipReason;
                cases.Add(DockerCase(
                    skipReason,
                    "FsxVers" + compact,
                    "xfstests fsx on a vers=" + version + " kernel mount finds no data mismatch, and the server holds no state or descriptor afterwards",
                    cancellationToken => HardeningStressSupport.RunSingleClientWorkloadAsync(version, "fsx", cancellationToken)));
                string fsstressSkip = skipReason;
                if (fsstressSkip.Length == 0 && version == "4.0")
                {
                    // Probed only when Docker is available, so a machine without Docker never builds a state manager here.
                    fsstressSkip = HardeningNfs40OpenUpgradeProbe.SkipReason ?? string.Empty;
                }

                cases.Add(DockerCase(
                    fsstressSkip,
                    "FsstressVers" + compact,
                    "xfstests fsstress (4 processes) on a vers=" + version + " kernel mount completes without errors or hangs, and the server holds no state or descriptor afterwards",
                    cancellationToken => HardeningStressSupport.RunSingleClientWorkloadAsync(version, "fsstress", cancellationToken)));
                cases.Add(DockerCase(
                    skipReason,
                    "KillRestartVers" + compact,
                    "A vers=" + version + " kernel client keeps writing while Sample.OpenNfsServer is killed and restarted with its persistent handles; every fsync'd generation is intact through a fresh mount and on the server's disk",
                    cancellationToken => HardeningStressCrashSupport.RunKillRestartAsync(version, cancellationToken)));
            }

            cases.Add(DockerCase(
                HardeningStressEnvironment.SkipReason,
                "InProcessRestartVers40",
                "A vers=4.0 kernel client keeps writing while the in-process server application is stopped and restarted with no NFSv4 state; every fsync'd generation is intact and the server holds nothing afterwards",
                cancellationToken => HardeningStressCrashSupport.RunInProcessRestartAsync("4.0", cancellationToken)));
            cases.Add(DockerCase(
                HardeningStressEnvironment.SkipReason,
                "InProcessRestartVers41",
                "A vers=4.1 kernel client keeps writing while the in-process server application is stopped and restarted with no NFSv4 state; every fsync'd generation is intact and the server holds nothing afterwards",
                cancellationToken => HardeningStressCrashSupport.RunInProcessRestartAsync("4.1", cancellationToken)));
            string sharedSkip = HardeningStressEnvironment.SkipReason;
            if (sharedSkip.Length == 0)
            {
                // The vers=4.0 client in this case leaks opens on a server that does not upgrade an open (RFC 7530 9.11).
                sharedSkip = HardeningNfs40OpenUpgradeProbe.SkipReason ?? string.Empty;
            }

            cases.Add(DockerCase(
                sharedSkip,
                "SharedFilesFourClientsMixedVersions",
                "Four kernel clients (vers=3, 4.0, 4.1, 4.1) write their own stripes of the same files concurrently; peers only ever read whole sectors, and after a remount all four read identical, complete files",
                HardeningStressSharedSupport.RunSharedFilesAsync));
            cases.Add(new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: "WriteVerifierChangesAcrossCrash",
                displayName: "An UNSTABLE WRITE before Sample.OpenNfsServer is killed and a COMMIT after the restart get different verifiers; within one instance they match (RFC 1813 3.3.7, 3.3.21; RFC 8881 18.32.3, 18.3.3)",
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: HardeningStressCrashSupport.RunWriteVerifierAcrossRestartAsync));

            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: Linux kernel client stress and data integrity",
                cases: cases);
        }

        private static TestCaseDescriptor DockerCase(string skipReason, string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                skipReason: skipReason.Length == 0 ? null : skipReason,
                executeAsync: execute);
        }
    }
}
