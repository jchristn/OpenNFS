namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Several kernel clients (separate containers; vers=3, 4.0 and two at 4.1; see HardeningStressEnvironment.V42SkipReason for 4.2) write their own stripes of the same files at the
    /// same time, fsync'ing each stripe, and read their peers' stripes while they do; every sector they read must be a whole
    /// sector some peer wrote. Then every client remounts and checks every file byte for byte, and all agree on the digest.
    /// </summary>
    internal static class HardeningStressSharedSupport
    {
        private static readonly string[] _ClientVersions = new[] { "3", "4.0", "4.1", "4.1" };

        internal static async Task RunSharedFilesAsync(CancellationToken cancellationToken)
        {
            const string Scenario = "shared";
            int rounds = Math.Max(4, HardeningStressEnvironment.Seconds / 2);
            const int Files = 12;
            int clients = _ClientVersions.Length;
            string directory = HardeningStressSupport.MountPoint + "/shared";

            await using HardeningStressServer server = await HardeningStressServer.StartAsync(Scenario, cancellationToken).ConfigureAwait(false);
            List<HardeningStressContainer> containers = new List<HardeningStressContainer>();
            try
            {
                for (int index = 0; index < clients; index++)
                {
                    containers.Add(await HardeningStressContainer.StartAsync("shared" + index.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false));
                }

                for (int index = 0; index < clients; index++)
                {
                    await containers[index].ExecCheckedAsync(server.MountCommand(_ClientVersions[index], HardeningStressSupport.MountPoint), TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                }

                await containers[0].ExecCheckedAsync("mkdir -p " + directory, TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);

                List<Task<string>> writers = new List<Task<string>>();
                for (int index = 0; index < clients; index++)
                {
                    writers.Add(containers[index].RunWorkloadAsync(
                        "shared --dir " + directory + " --client " + index.ToString(CultureInfo.InvariantCulture) + " --clients " + clients.ToString(CultureInfo.InvariantCulture)
                        + " --files " + Files.ToString(CultureInfo.InvariantCulture) + " --rounds " + rounds.ToString(CultureInfo.InvariantCulture) + " --phase write",
                        HardeningStressEnvironment.WorkloadTimeout,
                        cancellationToken));
                }

                string[] writeResults = await Task.WhenAll(writers).ConfigureAwait(false);

                List<string> digests = new List<string>();
                for (int index = 0; index < clients; index++)
                {
                    // A fresh mount: what is checked comes from the server, not from this client's page cache.
                    await containers[index].ExecCheckedAsync("umount " + HardeningStressSupport.MountPoint, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);
                    await containers[index].ExecCheckedAsync(server.MountCommand(_ClientVersions[index], HardeningStressSupport.MountPoint), TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                    string verify = await containers[index].RunWorkloadAsync(
                        "shared --dir " + directory + " --client " + index.ToString(CultureInfo.InvariantCulture) + " --clients " + clients.ToString(CultureInfo.InvariantCulture)
                        + " --files " + Files.ToString(CultureInfo.InvariantCulture) + " --rounds " + rounds.ToString(CultureInfo.InvariantCulture) + " --phase verify",
                        TimeSpan.FromMinutes(5),
                        cancellationToken).ConfigureAwait(false);
                    string line = HardeningStressSupport.LastResultLine(verify);
                    digests.Add(line.Substring(line.IndexOf("sha256=", StringComparison.Ordinal)));
                    Console.WriteLine("[shared] vers=" + _ClientVersions[index] + " " + HardeningStressSupport.LastResultLine(writeResults[index]) + "; " + line);
                }

                for (int index = 1; index < digests.Count; index++)
                {
                    if (!string.Equals(digests[0], digests[index], StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("[shared] clients disagree on the file contents: vers=" + _ClientVersions[0] + " " + digests[0] + ", vers=" + _ClientVersions[index] + " " + digests[index]);
                    }
                }

                await containers[0].ExecCheckedAsync("rm -rf " + directory, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                for (int index = 0; index < clients; index++)
                {
                    await containers[index].ExecCheckedAsync("umount " + HardeningStressSupport.MountPoint, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                for (int index = 0; index < containers.Count; index++)
                {
                    await containers[index].DisposeAsync().ConfigureAwait(false);
                }
            }

            await HardeningStressSupport.AssertServerReleasedEverythingAsync(server, Scenario, cancellationToken).ConfigureAwait(false);
        }
    }
}
