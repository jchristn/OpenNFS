namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// The server is killed mid-I/O and restarted with its persistent filehandle mapping. A kernel client keeps writing
    /// through the outage on a hard mount; afterwards every generation it fsync'd (and journaled only after fsync returned)
    /// must be intact, read through a fresh mount and straight from the server's disk. The write verifier must change
    /// across the restart so the client resends what was UNSTABLE (RFC 1813 Section 3.3.7 and 3.3.21, RFC 8881 Section
    /// 18.32.3 and 18.3.3).
    /// </summary>
    internal static class HardeningStressCrashSupport
    {
        private const string Journal = "/tmp/onfs-integrity.journal";
        private const string WriterLog = "/tmp/onfs-integrity-writer.log";

        internal static async Task RunKillRestartAsync(string version, CancellationToken cancellationToken)
        {
            string scenario = "crash-v" + version.Replace(".", string.Empty, StringComparison.Ordinal);
            await using HardeningStressSampleServer server = await HardeningStressSampleServer.StartAsync(scenario, graceSeconds: 5, cancellationToken).ConfigureAwait(false);
            await RunCrashWorkloadAsync(
                scenario,
                version,
                server.MountCommand(version, HardeningStressSupport.MountPoint),
                Path.Combine(server.RootDirectory, "journal.txt"),
                Path.Combine(server.SourcePath, scenario),
                async () =>
                {
                    int killedPid = server.ProcessId;
                    await server.KillAsync().ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                    await server.RestartAsync(cancellationToken).ConfigureAwait(false);
                    return "killed pid " + killedPid + ", restarted as pid " + server.ProcessId;
                },
                cancellationToken).ConfigureAwait(false);

            IReadOnlyList<string> descriptors = HardeningOpenDescriptorProbe.ListOpenPaths(server.ProcessId, server.SourcePath);
            Stopwatch release = Stopwatch.StartNew();
            while (descriptors.Count != 0 && release.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                descriptors = HardeningOpenDescriptorProbe.ListOpenPaths(server.ProcessId, server.SourcePath);
            }

            if (descriptors.Count != 0)
            {
                throw new InvalidOperationException("[" + scenario + "] after the client unmounted, the restarted server (pid " + server.ProcessId + ") still has " + descriptors.Count + " descriptors open under the export: " + string.Join(", ", descriptors));
            }

            Console.WriteLine("[" + scenario + "] the restarted server holds no descriptors under the export.");
        }

        /// <summary>
        /// The same crash workload against the in-process server, restarted by stopping the application and starting a new
        /// one on the same ports (every NFSv4 state is lost). Set <c>OPENNFS_STRESS_TRACE</c> to log every NFSv4 operation.
        /// </summary>
        internal static async Task RunInProcessRestartAsync(string version, CancellationToken cancellationToken)
        {
            string scenario = "restart-v" + version.Replace(".", string.Empty, StringComparison.Ordinal);
            await using HardeningStressServer server = await HardeningStressServer.StartAsync(scenario, cancellationToken).ConfigureAwait(false);
            await RunCrashWorkloadAsync(
                scenario,
                version,
                server.MountCommand(version, HardeningStressSupport.MountPoint),
                Path.Combine(server.RootDirectory, "journal.txt"),
                Path.Combine(server.ExportRoot, scenario),
                async () =>
                {
                    await server.RestartAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                    return "stopped and restarted the application";
                },
                cancellationToken).ConfigureAwait(false);
            await HardeningStressSupport.AssertServerReleasedEverythingAsync(server, scenario, cancellationToken).ConfigureAwait(false);
        }

        private static async Task RunCrashWorkloadAsync(
            string scenario,
            string version,
            string mountCommand,
            string journalCopy,
            string serverDirectory,
            Func<Task<string>> crash,
            CancellationToken cancellationToken)
        {
            int seconds = HardeningStressEnvironment.Seconds;
            int seed = HardeningStressSupport.SeedFor(scenario);
            string directory = HardeningStressSupport.MountPoint + "/" + scenario;
            List<string> events = new List<string>();
            await using (HardeningStressContainer client = await HardeningStressContainer.StartAsync(scenario, cancellationToken).ConfigureAwait(false))
            {
                await client.ExecCheckedAsync(mountCommand, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                await client.ExecCheckedAsync(
                    "mkdir -p " + directory + " && rm -f " + Journal + ".stop && (nohup python3 " + HardeningStressEnvironment.ContainerScriptPath + " integrity --dir " + directory
                    + " --seconds 86400 --seed " + seed.ToString(CultureInfo.InvariantCulture)
                    + " --journal " + Journal + " --phase write > " + WriterLog + " 2>&1 &)",
                    TimeSpan.FromMinutes(1),
                    cancellationToken).ConfigureAwait(false);

                // Crash the server whenever the client has committed new generations since it last came back (so every
                // outage interrupts live I/O), until the run has lasted OPENNFS_STRESS_SECONDS and crashed at least once (twice for runs of 60 s or more).
                Stopwatch stopwatch = Stopwatch.StartNew();
                int crashes = 0;

                // Behind Docker Desktop a connection to the stopped server fails with ENETUNREACH rather than ECONNREFUSED,
                // and the kernel client then waits about 60 s before it reconnects, so the short default run crashes once.
                int requiredCrashes = seconds >= 60 ? 2 : 1;
                int committedAtRestart = 0;
                Stopwatch sinceRestart = Stopwatch.StartNew();
                while (true)
                {
                    await WaitForProgressAsync(client, committedAtRestart, scenario, events, cancellationToken).ConfigureAwait(false);
                    if (crashes > 0)
                    {
                        events.Add("first commit " + sinceRestart.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s after restart");
                    }

                    if (crashes >= requiredCrashes && stopwatch.Elapsed >= TimeSpan.FromSeconds(seconds))
                    {
                        break;
                    }

                    // Let the writer run a moment so the kill lands in the middle of a file, not between files.
                    await Task.Delay(TimeSpan.FromMilliseconds(700 + (crashes * 450)), cancellationToken).ConfigureAwait(false);
                    committedAtRestart = await CountJournalAsync(client, cancellationToken).ConfigureAwait(false);
                    string crashed = await crash().ConfigureAwait(false);
                    sinceRestart.Restart();
                    crashes++;
                    events.Add("t=" + stopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s with " + committedAtRestart + " generations committed: " + crashed);
                }

                await client.ExecCheckedAsync("touch " + Journal + ".stop", TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                Stopwatch drain = Stopwatch.StartNew();
                string writerOutput = string.Empty;
                while (true)
                {
                    DockerCommandResult log = await client.ExecAsync("cat " + WriterLog, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                    writerOutput = log.StandardOutput;
                    if (writerOutput.Contains("RESULT ", StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (drain.Elapsed > TimeSpan.FromMinutes(3))
                    {
                        string hung = await client.DescribeHungTasksAsync().ConfigureAwait(false);
                        throw new TimeoutException("[" + scenario + "] the writer did not stop after the server restarts. " + string.Join("; ", events) + Environment.NewLine + writerOutput + Environment.NewLine + hung);
                    }

                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }

                if (!writerOutput.Contains("RESULT OK", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("[" + scenario + "] the writer failed across the server restarts (" + string.Join("; ", events) + "): " + writerOutput);
                }

                // Verify through a fresh mount (no page cache from the writer) and copy the journal out.
                await client.ExecCheckedAsync("umount " + HardeningStressSupport.MountPoint, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);
                await client.ExecCheckedAsync(mountCommand, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                string verify = await client.RunWorkloadAsync(
                    "integrity --dir " + directory + " --journal " + Journal + " --phase verify",
                    TimeSpan.FromMinutes(5),
                    cancellationToken).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string> { "cp", client.Name + ":" + Journal, journalCopy },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                await client.ExecCheckedAsync("umount " + HardeningStressSupport.MountPoint, TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false);
                Console.WriteLine("[" + scenario + "] seed=" + seed + " " + HardeningStressSupport.LastResultLine(writerOutput) + "; " + HardeningStressSupport.LastResultLine(verify) + "; " + string.Join("; ", events));
            }

            int checkedFiles = VerifyJournalOnDisk(journalCopy, serverDirectory, scenario);
            Console.WriteLine("[" + scenario + "] " + checkedFiles + " files match the journal on the server's disk.");
        }

        /// <summary>
        /// A WRITE answered UNSTABLE before a crash, then a COMMIT after the restart: the COMMIT verifier differs from the
        /// WRITE verifier, which tells the client to send the data again. Without a crash the verifiers match.
        /// </summary>
        internal static async Task RunWriteVerifierAcrossRestartAsync(CancellationToken cancellationToken)
        {
            await using HardeningStressSampleServer server = await HardeningStressSampleServer.StartAsync("verifier", graceSeconds: 0, cancellationToken).ConfigureAwait(false);
            byte[] fileHandle = await LookupHelloAsync(server, cancellationToken).ConfigureAwait(false);
            byte[] payload = Encoding.ASCII.GetBytes("unstable-before-crash");

            byte[] writeVerifier;
            byte[] commitSameBoot;
            await using (OpenNfsClient client = await ConnectV3Async(server, cancellationToken).ConfigureAwait(false))
            {
                OpenNfsV3WriteResult write = await client.Files.WriteV3Async(fileHandle, 0UL, OpenNfsWriteStability.Unstable, payload, cancellationToken).ConfigureAwait(false);
                if (!write.IsSuccess || write.Verifier.Length != 8)
                {
                    throw new InvalidOperationException("UNSTABLE WRITE failed: " + write.Status);
                }

                writeVerifier = write.Verifier.ToArray();
                OpenNfsV3CommitResult commit = await client.Files.CommitV3Async(fileHandle, 0UL, 0U, cancellationToken).ConfigureAwait(false);
                if (!commit.IsSuccess)
                {
                    throw new InvalidOperationException("COMMIT failed: " + commit.Status);
                }

                commitSameBoot = commit.Verifier.ToArray();
                _ = await client.Files.WriteV3Async(fileHandle, 0UL, OpenNfsWriteStability.Unstable, payload, cancellationToken).ConfigureAwait(false);
            }

            if (!writeVerifier.AsSpan().SequenceEqual(commitSameBoot))
            {
                throw new InvalidOperationException("Within one server instance the COMMIT verifier (" + Convert.ToHexString(commitSameBoot) + ") differs from the WRITE verifier (" + Convert.ToHexString(writeVerifier) + "); clients would resend every write.");
            }

            await server.KillAsync().ConfigureAwait(false);
            await server.RestartAsync(cancellationToken).ConfigureAwait(false);

            await using (OpenNfsClient client = await ConnectV3Async(server, cancellationToken).ConfigureAwait(false))
            {
                OpenNfsV3CommitResult commit = await client.Files.CommitV3Async(fileHandle, 0UL, 0U, cancellationToken).ConfigureAwait(false);
                if (!commit.IsSuccess)
                {
                    throw new InvalidOperationException("COMMIT after the restart failed: " + commit.Status + " (the persistent filehandle must still resolve).");
                }

                if (commit.Verifier.Span.SequenceEqual(writeVerifier))
                {
                    throw new InvalidOperationException("The COMMIT verifier after a crash and restart equals the pre-crash WRITE verifier " + Convert.ToHexString(writeVerifier) + "; a client would not resend UNSTABLE data the crash lost (RFC 1813 Section 3.3.21).");
                }

                Console.WriteLine("[verifier] before crash " + Convert.ToHexString(writeVerifier) + ", after restart " + Convert.ToHexString(commit.Verifier.Span));
            }
        }

        private static async Task<OpenNfsClient> ConnectV3Async(HardeningStressSampleServer server, CancellationToken cancellationToken)
        {
            OpenNfsClient client = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.NfsV3Port).Build();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task<byte[]> LookupHelloAsync(HardeningStressSampleServer server, CancellationToken cancellationToken)
        {
            byte[] rootHandle;
            await using (OpenNfsClient mountClient = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.MountPort).Build())
            {
                await mountClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsMountV3Result mount = await mountClient.Exports.MountV3Async(HardeningStressSampleServer.ExportPath, cancellationToken).ConfigureAwait(false);
                if (!mount.IsSuccess)
                {
                    throw new InvalidOperationException("MOUNT failed: " + mount.Status);
                }

                rootHandle = mount.RootFileHandle.ToArray();
            }

            await using OpenNfsClient client = await ConnectV3Async(server, cancellationToken).ConfigureAwait(false);
            OpenNfsV3LookupResult lookup = await client.Directories.LookupV3Async(rootHandle, "hello.txt", cancellationToken).ConfigureAwait(false);
            if (!lookup.IsSuccess)
            {
                throw new InvalidOperationException("LOOKUP hello.txt failed: " + lookup.Status);
            }

            return lookup.ObjectFileHandle.ToArray();
        }

        private static async Task WaitForProgressAsync(HardeningStressContainer client, int committedBefore, string scenario, List<string> events, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (true)
            {
                int committed = await CountJournalAsync(client, cancellationToken).ConfigureAwait(false);
                if (committed >= committedBefore + 3)
                {
                    return;
                }

                if (stopwatch.Elapsed > TimeSpan.FromMinutes(4))
                {
                    DockerCommandResult log = await client.ExecAsync("cat " + WriterLog, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                    string hung = await client.DescribeHungTasksAsync().ConfigureAwait(false);
                    throw new TimeoutException(
                        "[" + scenario + "] the client committed nothing new for 4 minutes (" + committed + " generations so far). " + string.Join("; ", events)
                        + Environment.NewLine + log.StandardOutput + Environment.NewLine + hung);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<int> CountJournalAsync(HardeningStressContainer client, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await client.ExecAsync("cat " + Journal + " 2>/dev/null | wc -l", TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            return int.TryParse(result.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ? count : -1;
        }

        private static int VerifyJournalOnDisk(string journalPath, string directory, string scenario)
        {
            Dictionary<int, string[]> latest = new Dictionary<int, string[]>();
            foreach (string line in File.ReadAllLines(journalPath))
            {
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 4)
                {
                    latest[int.Parse(parts[0], CultureInfo.InvariantCulture)] = parts;
                }
            }

            if (latest.Count == 0)
            {
                throw new InvalidOperationException("[" + scenario + "] the writer committed nothing.");
            }

            foreach (KeyValuePair<int, string[]> entry in latest)
            {
                string path = Path.Combine(directory, "integrity-" + entry.Key.ToString("D3", CultureInfo.InvariantCulture) + ".dat");
                byte[] data = File.ReadAllBytes(path);
                string digest = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
                long length = long.Parse(entry.Value[2], CultureInfo.InvariantCulture);
                if (data.Length != length || !string.Equals(digest, entry.Value[3], StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "[" + scenario + "] on the server's disk " + path + " (generation " + entry.Value[1] + ") has " + data.Length + " bytes sha256 " + digest
                        + "; the client committed " + length + " bytes sha256 " + entry.Value[3] + ".");
                }
            }

            return latest.Count;
        }
    }
}
