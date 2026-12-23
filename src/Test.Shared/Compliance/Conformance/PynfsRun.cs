namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Runs a pynfs server suite (<c>nfs4.0</c> or <c>nfs4.1</c> at a minor version) through the existing pynfs harness
    /// (<see cref="NfsV41DockerRunner"/>, <see cref="NfsV41PynfsComparison"/>) and requires the failures to match the
    /// checked-in list exactly: an unlisted failure and a listed test that passed both fail the run.
    /// </summary>
    internal static class PynfsRun
    {
        // The NFSv4.0 listener advertises a fixed 300 second lease, and the lease tests of pynfs nfs4.0 (CLOSE after
        // expiry, RPLY10 and others) each sleep up to twice the lease: the full nfs4.0 run takes about an hour.
        private static readonly TimeSpan _Timeout = TimeSpan.FromMinutes(120);

        /// <summary>
        /// Gets the expected-failures list path, for example for <c>nfs40</c>.
        /// </summary>
        /// <param name="listName">List name without the <c>-expected-failures.txt</c> suffix.</param>
        /// <returns>The absolute path.</returns>
        internal static string GetExpectedFailuresPath(string listName)
        {
            return Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "pynfs", listName + "-expected-failures.txt");
        }

        /// <summary>
        /// Runs pynfs and compares.
        /// </summary>
        /// <param name="label">Label for messages.</param>
        /// <param name="target">Server as seen from the container.</param>
        /// <param name="suiteDirectory"><c>nfs4.0</c> or <c>nfs4.1</c>.</param>
        /// <param name="minorVersion">Minor version.</param>
        /// <param name="selection">Flags and test codes to run.</param>
        /// <param name="listName">Expected-failures list name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The comparison.</returns>
        /// <exception cref="InvalidOperationException">pynfs wrote no results, or the failures differ from the list.</exception>
        internal static async Task<NfsV41PynfsComparison> RunAsync(
            string label,
            NfsV41DockerTarget target,
            string suiteDirectory,
            int minorVersion,
            IReadOnlyList<string> selection,
            string listName,
            CancellationToken cancellationToken)
        {
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(GetExpectedFailuresPath(listName));
            NfsV41PynfsRunResult run = await NfsV41DockerRunner.RunPynfsAsync(
                target,
                suiteDirectory,
                minorVersion,
                "onfs-comp-conf-pynfs-",
                selection,
                _Timeout,
                cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(run.ResultsJson))
            {
                throw new InvalidOperationException(
                    label + ": pynfs wrote no results JSON (exit code " + run.Container.ExitCode + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardError));
            }

            string? resultsFile = Environment.GetEnvironmentVariable("OPENNFS_PYNFS_RESULTS_FILE");
            if (!string.IsNullOrWhiteSpace(resultsFile))
            {
                // Keeps pynfs's own results (including why tests were skipped) for inspection.
                await File.WriteAllTextAsync(resultsFile, run.ResultsJson, cancellationToken).ConfigureAwait(false);
            }

            NfsV41PynfsComparison comparison = NfsV41PynfsComparison.Compare(run.ResultsJson, expected);
            string description = comparison.Describe(label);
            Console.WriteLine(description);
            if (!comparison.IsSuccess || comparison.UnexpectedPasses.Count > 0)
            {
                throw new InvalidOperationException(
                    description + Environment.NewLine + "pynfs output (tail):" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardOutput));
            }

            return comparison;
        }
    }
}
