namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Shared steps of the Docker stress cases: run a timed workload on one kernel client mount, and prove afterwards that
    /// the server let go of everything (open state, locks, delegations, sessions, retained files, file descriptors).
    /// </summary>
    internal static class HardeningStressSupport
    {
        internal const string MountPoint = "/mnt/onfs";

        private static readonly TimeSpan _ReleaseDeadline = TimeSpan.FromSeconds(30);

        internal static async Task RunSingleClientWorkloadAsync(string version, string mode, CancellationToken cancellationToken)
        {
            string scenario = mode + "-v" + version.Replace(".", string.Empty, StringComparison.Ordinal);
            await using HardeningStressServer server = await HardeningStressServer.StartAsync(scenario, cancellationToken).ConfigureAwait(false);
            await using (HardeningStressContainer client = await HardeningStressContainer.StartAsync(scenario, cancellationToken).ConfigureAwait(false))
            {
                await client.ExecCheckedAsync(server.MountCommand(version, MountPoint), TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                int seconds = HardeningStressEnvironment.Seconds;
                int seed = SeedFor(scenario);
                Stopwatch stopwatch = Stopwatch.StartNew();
                string output = await client.RunWorkloadAsync(
                    mode + " --dir " + MountPoint + "/" + scenario + " --seconds " + seconds.ToString(CultureInfo.InvariantCulture)
                    + " --seed " + seed.ToString(CultureInfo.InvariantCulture) + " --procs 4",
                    HardeningStressEnvironment.WorkloadTimeout,
                    cancellationToken).ConfigureAwait(false);
                Console.WriteLine("[" + scenario + "] seed=" + seed + " elapsed=" + stopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s " + LastResultLine(output));
                await client.ExecCheckedAsync("rm -rf " + MountPoint + "/" + scenario + " && umount " + MountPoint, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);
            }

            await AssertServerReleasedEverythingAsync(server, scenario, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Waits (up to 30 seconds) until the server holds no NFSv4 open, lock or delegation state, no NFSv4.1 session, no
        /// retained (removed but open) file, and no file descriptor under its directory; throws with the leftovers otherwise.
        /// </summary>
        internal static async Task AssertServerReleasedEverythingAsync(HardeningStressServer server, string scenario, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            string last = string.Empty;
            while (true)
            {
                StringBuilder leftovers = new StringBuilder();
                IReadOnlyDictionary<string, long> gauges = HardeningStateGauges.Read();
                foreach (KeyValuePair<string, long> gauge in gauges)
                {
                    if (gauge.Value != 0)
                    {
                        leftovers.Append(gauge.Key).Append('=').Append(gauge.Value).Append("; ");
                    }
                }

                if (server.RetainedFileCount != 0)
                {
                    leftovers.Append("retained files=").Append(server.RetainedFileCount).Append("; ");
                }

                IReadOnlyList<string> withState = await server.FindPathsWithStateAsync(cancellationToken).ConfigureAwait(false);
                if (withState.Count != 0)
                {
                    leftovers.Append("paths with state=").Append(withState.Count).Append(" (").Append(string.Join(", ", Take(withState, 5))).Append("); ");
                }

                IReadOnlyList<string> descriptors = HardeningOpenDescriptorProbe.ListOpenPaths(Environment.ProcessId, server.RootDirectory);
                if (descriptors.Count != 0)
                {
                    leftovers.Append("open descriptors=").Append(descriptors.Count).Append(" (").Append(string.Join(", ", Take(descriptors, 5))).Append("); ");
                }

                if (leftovers.Length == 0)
                {
                    Console.WriteLine("[" + scenario + "] server released everything after " + stopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s (" + HardeningStateGauges.Describe(gauges) + ")");
                    return;
                }

                last = leftovers.ToString();
                if (stopwatch.Elapsed >= _ReleaseDeadline)
                {
                    throw new InvalidOperationException(
                        "[" + scenario + "] after every client unmounted, the server still holds: " + last);
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }

        internal static int SeedFor(string scenario)
        {
            string? raw = Environment.GetEnvironmentVariable("OPENNFS_STRESS_SEED");
            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
            {
                return seed;
            }

            return Math.Abs(HashCode.Combine(scenario, DateTime.UtcNow.Ticks)) % 1000000 + 1;
        }

        internal static string LastResultLine(string output)
        {
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int index = lines.Length - 1; index >= 0; index--)
            {
                if (lines[index].StartsWith("RESULT ", StringComparison.Ordinal))
                {
                    return lines[index].Trim();
                }
            }

            return string.Empty;
        }

        private static IEnumerable<string> Take(IReadOnlyList<string> items, int count)
        {
            for (int index = 0; index < items.Count && index < count; index++)
            {
                yield return items[index];
            }
        }
    }
}
