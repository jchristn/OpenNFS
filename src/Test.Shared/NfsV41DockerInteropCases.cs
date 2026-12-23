namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 interop against real peers in Docker: the Linux kernel client mounting with <c>vers=4.1</c>
    /// and running an ordinary file workload, and the pynfs NFSv4.1 server suite (RFC 8881). The OpenNFS
    /// cases serve a <see cref="OpenNFS.Server.FileSystems.LocalNfsFileSystem"/> over a temporary directory;
    /// the knfsd cases run the same peers against the Linux kernel NFS server to self-check the harness.
    /// </summary>
    internal static class NfsV41DockerInteropCases
    {
        internal const string LinuxWorkloadCaseId = "LinuxKernelClientVers41WorkloadAgainstOpenNfs";
        internal const string PynfsCaseId = "PynfsNfs41SuiteAgainstOpenNfs";
        internal const string KnfsdLinuxWorkloadCaseId = "LinuxKernelClientVers41WorkloadAgainstKnfsdHarnessSelfCheck";
        internal const string KnfsdPynfsCaseId = "PynfsNfs41SuiteAgainstKnfsdHarnessSelfCheck";

        private const int WorkloadFileCount = 3000;

        private static readonly string[] _WorkloadSteps = new[]
        {
            "mount", "mkdir", "create-write-read", "rename", "hardlink", "symlink", "chmod", "truncate",
            "flock", "fcntl", "o-excl", "tar", "remove", "umount",
        };

        private static readonly TimeSpan _WorkloadTimeout = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan _PynfsTimeout = TimeSpan.FromMinutes(40);

        /// <summary>
        /// Gets the cases that run the Linux kernel client workload and pynfs NFSv4.1 against OpenNFS.
        /// </summary>
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(string suiteId = "NfsV41Suites")
        {
            string? skipReason = NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: LinuxWorkloadCaseId,
                    displayName: "Linux kernel client mounts OpenNFS with vers=4.1 and runs create, write, read, rename, link, symlink, chmod, truncate, flock, fcntl, O_EXCL and a tar extract and verify",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: ExecuteLinuxWorkloadAgainstOpenNfsAsync),

                new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: PynfsCaseId,
                    displayName: "pynfs nfs4.1/testserver.py runs all tests against OpenNFS with no failures outside scripts/interop/pynfs/nfs41-expected-failures.txt",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: ExecutePynfsAgainstOpenNfsAsync),
            };
        }

        /// <summary>
        /// Gets the harness self-check cases that run the same peers against the Linux kernel NFS server.
        /// </summary>
        internal static IReadOnlyList<TestCaseDescriptor> CreateKnfsdSelfCheckCases(string suiteId = "NfsV41Suites")
        {
            string? skipReason = NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: KnfsdLinuxWorkloadCaseId,
                    displayName: "Harness self-check: the vers=4.1 Linux client workload passes against the Linux kernel NFS server",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: ExecuteLinuxWorkloadAgainstKnfsdAsync),

                new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: KnfsdPynfsCaseId,
                    displayName: "Harness self-check: pynfs nfs4.1 runs all tests against the Linux kernel NFS server with no failures outside scripts/interop/pynfs/nfs41-knfsd-expected-failures.txt",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: ExecutePynfsAgainstKnfsdAsync),
            };
        }

        internal static async Task RunLinuxWorkloadAsync(NfsV41DockerTarget target, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await NfsV41DockerRunner.RunLinuxWorkloadAsync(
                target,
                WorkloadFileCount,
                _WorkloadTimeout,
                cancellationToken).ConfigureAwait(false);

            List<string> missing = new List<string>();
            for (int index = 0; index < _WorkloadSteps.Length; index++)
            {
                if (!result.StandardOutput.Contains("STEP " + _WorkloadSteps[index] + " OK", StringComparison.Ordinal))
                {
                    missing.Add(_WorkloadSteps[index]);
                }
            }

            if (result.ExitCode != 0 || missing.Count > 0 || !result.StandardOutput.Contains("ALL STEPS OK", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The vers=4.1 Linux client workload against " + target.ServerHost + ":" + target.ServerPort
                    + " failed (exit code " + result.ExitCode + "; steps not reached: " + string.Join(", ", missing) + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + result.StandardOutput
                    + Environment.NewLine + "stderr:" + Environment.NewLine + result.StandardError);
            }
        }

        internal static async Task<NfsV41PynfsComparison> RunPynfsAsync(
            NfsV41DockerTarget target,
            IReadOnlyDictionary<string, string> expectedFailures,
            CancellationToken cancellationToken)
        {
            NfsV41PynfsRunResult run = await NfsV41DockerRunner.RunPynfsAsync(
                target,
                new[] { "all" },
                _PynfsTimeout,
                cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(run.ResultsJson))
            {
                throw new InvalidOperationException(
                    "pynfs wrote no results JSON (exit code " + run.Container.ExitCode + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + Tail(run.Container.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + Tail(run.Container.StandardError));
            }

            NfsV41PynfsComparison comparison = NfsV41PynfsComparison.Compare(run.ResultsJson, expectedFailures);
            Console.WriteLine(comparison.Describe());
            if (!comparison.IsSuccess)
            {
                throw new InvalidOperationException(
                    comparison.Describe()
                    + Environment.NewLine + "pynfs output (tail):" + Environment.NewLine + Tail(run.Container.StandardOutput));
            }

            return comparison;
        }

        private static async Task ExecuteLinuxWorkloadAgainstOpenNfsAsync(CancellationToken cancellationToken)
        {
            await WithOpenNfsServerAsync(
                "linux-workload",
                target => RunLinuxWorkloadAsync(target, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecutePynfsAgainstOpenNfsAsync(CancellationToken cancellationToken)
        {
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(NfsV41DockerRunner.GetExpectedFailuresPath());
            await WithOpenNfsServerAsync(
                "pynfs",
                async target => { _ = await RunPynfsAsync(target, expected, cancellationToken).ConfigureAwait(false); },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteLinuxWorkloadAgainstKnfsdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41KnfsdPeer peer = await NfsV41KnfsdPeer.StartAsync(cancellationToken).ConfigureAwait(false);
            await RunLinuxWorkloadAsync(peer.Target, cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecutePynfsAgainstKnfsdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41KnfsdPeer peer = await NfsV41KnfsdPeer.StartAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(NfsV41DockerRunner.GetKnfsdExpectedFailuresPath());
            _ = await RunPynfsAsync(peer.Target, expected, cancellationToken).ConfigureAwait(false);
        }

        private static async Task WithOpenNfsServerAsync(
            string scenario,
            Func<NfsV41DockerTarget, Task> body,
            CancellationToken cancellationToken)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.V41Docker", scenario + "." + Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);

            try
            {
                int port = NfsV41DockerEnvironment.AllocateListenerPort();
                await using OpenNfsServerApplication application = new OpenNfsServerBuilder()
                    .WithServerName("onfs-v41-interop")
                    .UseLocalFileSystem()
                    .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                    .AddExport("/export", exportRoot)
                    .BuildApplication(new OpenNfsServerApplicationOptions
                    {
                        ListenerAddress = DockerHostListener.Address,
                        EnableNfsV3 = false,
                        EnableNfs40 = false,
                        EnableNfs41 = true,
                        EnableNfs42 = false,
                        MountPort = 0,
                        NfsPort = 0,
                        Nfs40Port = 0,
                        Nfs41Port = port,
                        Nfs42Port = 0,
                    });

                await application.StartAsync(cancellationToken).ConfigureAwait(false);
                await body(NfsV41DockerTarget.ForDockerHost(application.Nfs41Port, "/")).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    Directory.Delete(rootDirectory, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        private static string Tail(string text)
        {
            const int Limit = 8000;
            if (string.IsNullOrEmpty(text) || text.Length <= Limit)
            {
                return text ?? string.Empty;
            }

            return "..." + text.Substring(text.Length - Limit);
        }
    }
}
