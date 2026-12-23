namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs the NFSv4.1 interop peers (the Linux kernel client workload and pynfs) in named, privileged
    /// containers. Scripts and results move with <c>docker cp</c> so no host directory has to be shared with
    /// the Docker VM. Every container is named <c>onfs-v41-...</c> and removed afterwards.
    /// </summary>
    internal static class NfsV41DockerRunner
    {
        internal const string WorkloadScriptRelativePath = "scripts/interop/linux/nfs41-client-workload.sh";
        internal const string ExpectedFailuresRelativePath = "scripts/interop/pynfs/nfs41-expected-failures.txt";

        internal const string KnfsdExpectedFailuresRelativePath = "scripts/interop/pynfs/nfs41-knfsd-expected-failures.txt";

        private const string ContainerWorkloadPath = "/tmp/onfs-v41-nfs41-client-workload.sh";
        private const string ContainerResultsPath = "/tmp/onfs-v41-pynfs-results.json";

        internal static Task<DockerCommandResult> RunLinuxWorkloadAsync(
            NfsV41DockerTarget target,
            int fileCount,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            return RunLinuxWorkloadAsync(target, fileCount, timeout, "4.1", "onfs-v41-linux-", cancellationToken);
        }

        /// <summary>
        /// Runs the workload with the given mount version (vers=4.1 or vers=4.2) in a container whose name starts with the
        /// given prefix.
        /// </summary>
        internal static async Task<DockerCommandResult> RunLinuxWorkloadAsync(
            NfsV41DockerTarget target,
            int fileCount,
            TimeSpan timeout,
            string mountVersion,
            string containerNamePrefix,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentException.ThrowIfNullOrWhiteSpace(mountVersion);
            ArgumentException.ThrowIfNullOrWhiteSpace(containerNamePrefix);
            await NfsV41DockerImages.EnsureLinuxClientAsync(cancellationToken).ConfigureAwait(false);

            string containerName = containerNamePrefix + Guid.NewGuid().ToString("N");
            string scriptPath = Path.Combine(RepositoryPaths.GetRepositoryRoot(), WorkloadScriptRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string command = string.Join(
                " ",
                "env",
                "OPENNFS_NFS_VERS=" + QuoteShell(mountVersion),
                "sh",
                ContainerWorkloadPath,
                QuoteShell(target.ServerHost),
                target.ServerPort.ToString(CultureInfo.InvariantCulture),
                QuoteShell(target.ExportPath),
                fileCount.ToString(CultureInfo.InvariantCulture));

            try
            {
                await CreateContainerAsync(containerName, NfsV41DockerImages.LinuxClientImage, target, privileged: true, command, cancellationToken).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string> { "cp", scriptPath, containerName + ":" + ContainerWorkloadPath },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                return await DockerCli.RunAsync(
                    new List<string> { "start", "--attach", containerName },
                    cancellationToken,
                    timeout: timeout).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }

        internal static Task<NfsV41PynfsRunResult> RunPynfsAsync(
            NfsV41DockerTarget target,
            IReadOnlyList<string> testSelection,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            return RunPynfsAsync(target, "nfs4.1", 1, "onfs-v41-pynfs-", testSelection, timeout, cancellationToken);
        }

        /// <summary>
        /// Runs pynfs nfs4.1/testserver.py with the given --minorversion in a container whose name starts with the given prefix.
        /// </summary>
        internal static Task<NfsV41PynfsRunResult> RunPynfsAsync(
            NfsV41DockerTarget target,
            IReadOnlyList<string> testSelection,
            TimeSpan timeout,
            uint minorVersion,
            string containerNamePrefix,
            CancellationToken cancellationToken)
        {
            return RunPynfsAsync(target, "nfs4.1", (int)minorVersion, containerNamePrefix, testSelection, timeout, cancellationToken);
        }

        /// <summary>
        /// Runs a pynfs test server suite: <paramref name="suiteDirectory"/> is <c>nfs4.0</c> or <c>nfs4.1</c>, and
        /// <paramref name="minorVersion"/> the <c>--minorversion</c> passed to it. The container is named with
        /// <paramref name="containerPrefix"/> and removed afterwards.
        /// </summary>
        internal static async Task<NfsV41PynfsRunResult> RunPynfsAsync(
            NfsV41DockerTarget target,
            string suiteDirectory,
            int minorVersion,
            string containerPrefix,
            IReadOnlyList<string> testSelection,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(testSelection);
            ArgumentException.ThrowIfNullOrWhiteSpace(suiteDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(containerPrefix);
            await NfsV41DockerImages.EnsurePynfsAsync(cancellationToken).ConfigureAwait(false);

            string containerName = containerPrefix + Guid.NewGuid().ToString("N");
            List<string> words = new List<string>
            {
                "cd", suiteDirectory, "&&", "python3", "testserver.py",
                QuoteShell(target.ToPynfsUrl()),
                "--maketree",
                "--minorversion=" + minorVersion.ToString(CultureInfo.InvariantCulture),
                "--security=sys",
                "--jsonout=" + ContainerResultsPath,
            };
            for (int index = 0; index < testSelection.Count; index++)
            {
                words.Add(QuoteShell(testSelection[index]));
            }

            string command = string.Join(" ", words);
            string localResultsPath = Path.Combine(Path.GetTempPath(), containerName + ".json");

            try
            {
                await CreateContainerAsync(containerName, NfsV41DockerImages.PynfsImage, target, privileged: false, command, cancellationToken).ConfigureAwait(false);
                DockerCommandResult run = await DockerCli.RunAsync(
                    new List<string> { "start", "--attach", containerName },
                    cancellationToken,
                    timeout: timeout).ConfigureAwait(false);

                string json = string.Empty;
                DockerCommandResult copy = await DockerCli.RunAsync(
                    new List<string> { "cp", containerName + ":" + ContainerResultsPath, localResultsPath },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                if (copy.ExitCode == 0 && File.Exists(localResultsPath))
                {
                    json = await File.ReadAllTextAsync(localResultsPath, cancellationToken).ConfigureAwait(false);
                }

                return new NfsV41PynfsRunResult(run, json);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
                if (File.Exists(localResultsPath))
                {
                    File.Delete(localResultsPath);
                }
            }
        }

        internal static string GetExpectedFailuresPath()
        {
            return Path.Combine(RepositoryPaths.GetRepositoryRoot(), ExpectedFailuresRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        internal static string GetKnfsdExpectedFailuresPath()
        {
            return Path.Combine(RepositoryPaths.GetRepositoryRoot(), KnfsdExpectedFailuresRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static async Task CreateContainerAsync(
            string containerName,
            string image,
            NfsV41DockerTarget target,
            bool privileged,
            string command,
            CancellationToken cancellationToken)
        {
            List<string> arguments = new List<string> { "create", "--name", containerName };
            if (privileged)
            {
                arguments.Add("--privileged");
            }

            if (string.IsNullOrWhiteSpace(target.NetworkName))
            {
                arguments.Add("--add-host");
                arguments.Add("host.docker.internal:host-gateway");
            }
            else
            {
                arguments.Add("--network");
                arguments.Add(target.NetworkName);
            }

            arguments.Add(image);
            arguments.Add(command);
            await DockerCli.RunCheckedAsync(arguments, cancellationToken, timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        }

        private static string QuoteShell(string value)
        {
            return "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        }
    }
}
