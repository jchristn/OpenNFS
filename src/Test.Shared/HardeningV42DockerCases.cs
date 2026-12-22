namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// The Linux kernel client mounting OpenNFS with vers=4.2 (dedicated NFSv4.2 port and single NFS port) and pynfs
    /// nfs4.1/testserver.py with --minorversion=2. Containers are named onfs-hard-v42-... and the listener uses a port in
    /// 46560-46579. The cases skip when Docker or privileged containers are unavailable.
    /// </summary>
    internal static class HardeningV42DockerCases
    {
        internal const string ExpectedFailuresRelativePath = "scripts/interop/pynfs/nfs42-expected-failures.txt";

        private const int FirstPort = 46560;
        private const int LastPort = 46579;
        private const int WorkloadFileCount = 1000;
        private const string ContainerPrefix = "onfs-hard-v42-";

        private static readonly string[] _WorkloadSteps = new[]
        {
            "mount", "mkdir", "create-write-read", "rename", "hardlink", "symlink", "chmod", "truncate",
            "flock", "fcntl", "o-excl", "tar", "nfs42", "remove", "umount",
        };

        private static readonly TimeSpan _WorkloadTimeout = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan _PynfsTimeout = TimeSpan.FromMinutes(40);

        internal static string? SkipReason => NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;

        internal static Task LinuxWorkloadOnDedicatedPortAsync(CancellationToken cancellationToken)
        {
            return LinuxWorkloadAsync(HardeningV42Target.DedicatedPorts, cancellationToken);
        }

        internal static Task LinuxWorkloadOnSinglePortAsync(CancellationToken cancellationToken)
        {
            return LinuxWorkloadAsync(HardeningV42Target.SinglePort, cancellationToken);
        }

        internal static async Task PynfsMinorVersion2Async(CancellationToken cancellationToken)
        {
            string path = Path.Combine(RepositoryPaths.GetRepositoryRoot(), ExpectedFailuresRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(path);
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(HardeningV42Target.DedicatedPorts, true, true, AllocatePort(), true, cancellationToken).ConfigureAwait(false);
            NfsV41PynfsRunResult run = await NfsV41DockerRunner.RunPynfsAsync(
                NfsV41DockerTarget.ForDockerHost(server.Nfs42Port, "/"),
                new[] { "all" },
                _PynfsTimeout,
                2U,
                ContainerPrefix + "pynfs-",
                cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(run.ResultsJson))
            {
                throw new InvalidOperationException(
                    "pynfs --minorversion=2 wrote no results JSON (exit code " + run.Container.ExitCode + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + Tail(run.Container.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + Tail(run.Container.StandardError));
            }

            NfsV41PynfsComparison comparison = NfsV41PynfsComparison.Compare(run.ResultsJson, expected);
            Console.WriteLine(comparison.Describe());
            if (!comparison.IsSuccess)
            {
                throw new InvalidOperationException(comparison.Describe());
            }
        }

        private static async Task LinuxWorkloadAsync(HardeningV42Target target, CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(target, true, true, AllocatePort(), false, cancellationToken).ConfigureAwait(false);
            NfsV41DockerTarget docker = NfsV41DockerTarget.ForDockerHost(server.Nfs42Port, "/");
            DockerCommandResult result = await NfsV41DockerRunner.RunLinuxWorkloadAsync(
                docker,
                WorkloadFileCount,
                _WorkloadTimeout,
                "4.2",
                ContainerPrefix + "linux-",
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
                    "The vers=4.2 Linux client workload against port " + server.Nfs42Port + " (" + target + ") failed (exit code "
                    + result.ExitCode + "; steps not reached: " + string.Join(", ", missing) + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + result.StandardOutput
                    + Environment.NewLine + "stderr:" + Environment.NewLine + result.StandardError);
            }

            Nfs41WireAssert.True(server.CopyClone!.CopyCount + server.CopyClone.CloneCount > 0, "copy_file_range on a vers=4.2 mount must reach the host as a server-side COPY or CLONE.");
        }

        private static int AllocatePort()
        {
            for (int port = FirstPort; port <= LastPort; port++)
            {
                TcpListener? probe = null;
                try
                {
                    probe = new TcpListener(IPAddress.Loopback, port);
                    probe.Start();
                    return port;
                }
                catch (SocketException)
                {
                }
                finally
                {
                    probe?.Stop();
                }
            }

            throw new InvalidOperationException("No free TCP port in " + FirstPort + "-" + LastPort + ".");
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
