namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Runs Connectathon (cthon04 basic, general, special and lock) over a Linux kernel mount in a privileged
    /// container (<c>scripts/interop/connectathon/run-cthon04.sh</c>) and compares the per-test results with a
    /// checked-in expected-failures list. The pseudo test <c>MOUNT</c> is the mount itself: when it fails, no other
    /// test runs, so a list that expects <c>MOUNT</c> to fail passes only while the mount fails.
    /// </summary>
    internal static class ConnectathonRun
    {
        /// <summary>Driver script, relative to the repository root.</summary>
        internal const string ScriptRelativePath = "scripts/interop/connectathon/run-cthon04.sh";

        /// <summary>Environment variable that limits a run to some subsets (space-separated: basic general special lock).</summary>
        internal const string SubsetsVariable = "OPENNFS_CTHON_SUBSETS";

        private static readonly TimeSpan _Timeout = TimeSpan.FromMinutes(60);

        /// <summary>
        /// Gets the expected-failures list path for a list name, for example <c>cthon04-nfsv3</c>.
        /// </summary>
        /// <param name="listName">List name without the <c>-expected-failures.txt</c> suffix.</param>
        /// <returns>The absolute path.</returns>
        internal static string GetExpectedFailuresPath(string listName)
        {
            return Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "connectathon", listName + "-expected-failures.txt");
        }

        /// <summary>
        /// Runs the suite and throws unless the failures exactly match the list.
        /// </summary>
        /// <param name="label">Label for messages, for example <c>cthon04 vers=3 against OpenNFS</c>.</param>
        /// <param name="server">Server host as seen from the container.</param>
        /// <param name="remotePath">Remote path to mount.</param>
        /// <param name="mountOptions">Mount options.</param>
        /// <param name="networkName">Docker network to join, or null to reach the Docker host.</param>
        /// <param name="listName">Expected-failures list name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The comparison.</returns>
        /// <exception cref="InvalidOperationException">The run did not finish, or the failures differ from the list.</exception>
        internal static async Task<ConformanceComparison> RunAsync(
            string label,
            string server,
            string remotePath,
            string mountOptions,
            string? networkName,
            string listName,
            CancellationToken cancellationToken)
        {
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(GetExpectedFailuresPath(listName));
            await ConformanceImages.EnsureConnectathonAsync(cancellationToken).ConfigureAwait(false);
            DockerCommandResult result = await ConformanceContainer.RunScriptAsync(
                ConformanceImages.ConnectathonImage,
                "onfs-comp-conf-cthon-",
                ScriptRelativePath,
                BuildArguments(server, remotePath, mountOptions),
                networkName,
                _Timeout,
                cancellationToken).ConfigureAwait(false);

            if (!result.StandardOutput.Contains("CTHON DONE", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    label + ": the cthon04 driver did not finish (exit code " + result.ExitCode + ")."
                    + Environment.NewLine + "stdout (tail):" + Environment.NewLine + ConformanceText.Tail(result.StandardOutput)
                    + Environment.NewLine + "stderr (tail):" + Environment.NewLine + ConformanceText.Tail(result.StandardError));
            }

            string logPath = await ConformanceText.SaveLogAsync(label, result.StandardOutput, cancellationToken).ConfigureAwait(false);
            ConformanceOutcome outcome = ConformanceOutcome.Parse(result.StandardOutput, "CTHON");
            ConformanceComparison comparison = ConformanceComparison.Compare(label, outcome, expected);
            Console.WriteLine(comparison.Describe());
            Console.WriteLine("Full output: " + logPath);
            if (!comparison.IsSuccess)
            {
                throw new InvalidOperationException(
                    comparison.Describe() + Environment.NewLine + "Full output: " + logPath + Environment.NewLine + "cthon04 output (tail):" + Environment.NewLine + ConformanceText.Tail(result.StandardOutput));
            }

            return comparison;
        }

        private static List<string> BuildArguments(string server, string remotePath, string mountOptions)
        {
            List<string> arguments = new List<string> { server, remotePath, mountOptions };
            string? subsets = Environment.GetEnvironmentVariable(SubsetsVariable);
            if (!string.IsNullOrWhiteSpace(subsets))
            {
                arguments.Add(subsets);
            }

            return arguments;
        }
    }
}
