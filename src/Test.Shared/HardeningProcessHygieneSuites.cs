namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// The test helpers that start processes stop them again: a sample server whose start is cancelled before READY, a
    /// disposed sample server, and a <c>dotnet</c> or <c>docker</c> CLI call whose caller cancels, leave no process behind.
    /// Earlier runs leaked Sample.OpenNfsServer processes for hours because only the <c>dotnet run</c> parent was killed.
    /// </summary>
    internal static class HardeningProcessHygieneSuites
    {
        internal const string SuiteId = "HardeningProcessHygieneSuites";

        private static readonly TimeSpan _GoneDeadline = TimeSpan.FromSeconds(15);

        internal static TestSuiteDescriptor Create()
        {
            string dockerSkip = DockerInteropEnvironmentProbe.Current.IsAvailable ? string.Empty : DockerInteropEnvironmentProbe.Current.SkipReason ?? "Docker is unavailable.";
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: test helpers never leak server processes",
                cases: new List<TestCaseDescriptor>
                {
                    Case(
                        "SampleServerStartCancelledBeforeReadyLeavesNoProcess",
                        "Cancelling SampleOpenNfsServerProcess.StartAsync right after the process starts throws OperationCanceledException and the server process is gone",
                        ExecuteSampleCancelledMidStartAsync,
                        null),
                    Case(
                        "SampleServerDisposeLeavesNoProcess",
                        "Disposing a started SampleOpenNfsServerProcess kills it; the PID is gone and nothing stays registered",
                        ExecuteSampleDisposeAsync,
                        null),
                    Case(
                        "SampleServerRunsAsOneProcess",
                        "The sample server helper runs the built assembly directly, so the tracked PID is the server itself and has no child processes",
                        ExecuteSampleRunsAsOneProcessAsync,
                        null),
                    Case(
                        "DotnetCliCallerCancellationKillsChild",
                        "A DotnetCli call whose caller cancels kills the dotnet child (here a running sample server) instead of leaving it running",
                        ExecuteDotnetCliCancellationAsync,
                        null),
                    Case(
                        "DockerCliCallerCancellationKillsCli",
                        "A DockerCli call whose caller cancels kills the docker CLI process; the case removes the container it started",
                        ExecuteDockerCliCancellationAsync,
                        dockerSkip.Length == 0 ? null : dockerSkip),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute, string? skipReason)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                skipReason: skipReason,
                executeAsync: execute);
        }

        private static List<string> SampleArguments(string rootDirectory)
        {
            return new List<string>
            {
                "--source-path", Path.Combine(rootDirectory, "source"),
                "--mapping-path", Path.Combine(rootDirectory, "state", "handles.json"),
                "--listener-address", "127.0.0.1",
                "--mount-port", "0",
                "--nfs-port", "0",
                "--nfs40-port", "0",
                "--no-telemetry",
            };
        }

        private static async Task ExecuteSampleCancelledMidStartAsync(CancellationToken cancellationToken)
        {
            string rootDirectory = CreateRoot("cancel");
            try
            {
                int before = TestProcessRegistry.StartedProcessIds.Count;
                using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task<SampleOpenNfsServerProcess> start = SampleOpenNfsServerProcess.StartWithArgumentsAsync(SampleArguments(rootDirectory), cancellation.Token);

                // Cancel as soon as the process exists, long before the runtime can print READY.
                int processId = await WaitForNewProcessAsync(before, cancellationToken).ConfigureAwait(false);
                cancellation.Cancel();
                Stopwatch stopwatch = Stopwatch.StartNew();
                try
                {
                    SampleOpenNfsServerProcess unexpected = await start.ConfigureAwait(false);
                    await unexpected.DisposeAsync().ConfigureAwait(false);
                    throw new InvalidOperationException("StartWithArgumentsAsync completed although it was cancelled right after the process started.");
                }
                catch (OperationCanceledException)
                {
                }

                if (stopwatch.Elapsed > TimeSpan.FromSeconds(35))
                {
                    throw new InvalidOperationException("Cancellation took " + stopwatch.Elapsed + " to surface from StartWithArgumentsAsync.");
                }

                await AssertGoneAsync(processId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                DeleteRoot(rootDirectory);
            }
        }

        private static async Task ExecuteSampleDisposeAsync(CancellationToken cancellationToken)
        {
            string rootDirectory = CreateRoot("dispose");
            try
            {
                SampleOpenNfsServerProcess server = await SampleOpenNfsServerProcess.StartWithArgumentsAsync(SampleArguments(rootDirectory), cancellationToken).ConfigureAwait(false);
                int processId = server.ProcessId;
                if (!TestProcessRegistry.IsRunning(processId))
                {
                    throw new InvalidOperationException("The started sample server (PID " + processId + ") is not running.");
                }

                if (!TestProcessRegistry.IsRegistered(processId))
                {
                    throw new InvalidOperationException("The started sample server (PID " + processId + ") is not registered with the process registry.");
                }

                await server.DisposeAsync().ConfigureAwait(false);
                await AssertGoneAsync(processId, cancellationToken).ConfigureAwait(false);
                if (TestProcessRegistry.IsRegistered(processId))
                {
                    throw new InvalidOperationException("The disposed sample server (PID " + processId + ") is still registered with the process registry.");
                }
            }
            finally
            {
                DeleteRoot(rootDirectory);
            }
        }

        private static async Task ExecuteSampleRunsAsOneProcessAsync(CancellationToken cancellationToken)
        {
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            {
                return;
            }

            string rootDirectory = CreateRoot("tree");
            try
            {
                await using SampleOpenNfsServerProcess server = await SampleOpenNfsServerProcess.StartWithArgumentsAsync(SampleArguments(rootDirectory), cancellationToken).ConfigureAwait(false);
                using Process pgrep = new Process();
                pgrep.StartInfo = new ProcessStartInfo
                {
                    FileName = "pgrep",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                // -P lists children of one PID; it matches on the parent id, not on a command line pattern.
                pgrep.StartInfo.ArgumentList.Add("-P");
                pgrep.StartInfo.ArgumentList.Add(server.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                pgrep.Start();
                string children = (await pgrep.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).Trim();
                await pgrep.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                if (children.Length != 0)
                {
                    throw new InvalidOperationException("The sample server PID " + server.ProcessId + " has child processes (" + children.Replace('\n', ' ') + "); expected the helper to run the server assembly directly.");
                }

                if (!server.StandardOutput.Contains("READY ", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The sample server never printed READY.");
                }
            }
            finally
            {
                DeleteRoot(rootDirectory);
            }
        }

        private static async Task ExecuteDotnetCliCancellationAsync(CancellationToken cancellationToken)
        {
            string rootDirectory = CreateRoot("dotnetcli");
            try
            {
                string repositoryRoot = RepositoryPaths.GetRepositoryRoot();
                string assembly = Path.Combine(repositoryRoot, "src", "Sample.OpenNfsServer", "bin", "Release", InteropTargetFramework.Current, "Sample.OpenNfsServer.dll");
                if (!File.Exists(assembly))
                {
                    throw new FileNotFoundException("Build the solution in Release first; the sample assembly is missing.", assembly);
                }

                List<string> arguments = new List<string> { assembly };
                arguments.AddRange(SampleArguments(rootDirectory));
                int before = TestProcessRegistry.StartedProcessIds.Count;
                using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task<DotnetCommandResult> run = DotnetCli.RunAsync(arguments, repositoryRoot, cancellation.Token, TimeSpan.FromMinutes(5));
                int processId = await WaitForNewProcessAsync(before, cancellationToken).ConfigureAwait(false);

                // Let the server get going (it never exits on its own), then cancel the call.
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                cancellation.Cancel();
                try
                {
                    _ = await run.ConfigureAwait(false);
                    throw new InvalidOperationException("DotnetCli.RunAsync returned although the server it ran never exits and the call was cancelled.");
                }
                catch (OperationCanceledException)
                {
                }

                await AssertGoneAsync(processId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                DeleteRoot(rootDirectory);
            }
        }

        private static async Task ExecuteDockerCliCancellationAsync(CancellationToken cancellationToken)
        {
            string containerName = HardeningStressEnvironment.NamePrefix + "hygiene-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            try
            {
                await HardeningStressEnvironment.EnsureClientImageAsync(cancellationToken).ConfigureAwait(false);
                int before = TestProcessRegistry.StartedProcessIds.Count;
                using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task<DockerCommandResult> run = DockerCli.RunAsync(
                    new List<string> { "run", "--rm", "--name", containerName, HardeningStressEnvironment.ClientImage, "sleep 120" },
                    cancellation.Token,
                    timeout: TimeSpan.FromMinutes(5));
                int processId = await WaitForNewProcessAsync(before, cancellationToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                cancellation.Cancel();
                try
                {
                    _ = await run.ConfigureAwait(false);
                    throw new InvalidOperationException("DockerCli.RunAsync returned although 'sleep 120' was still running and the call was cancelled.");
                }
                catch (OperationCanceledException)
                {
                }

                await AssertGoneAsync(processId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }

        private static async Task<int> WaitForNewProcessAsync(int countBefore, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < TimeSpan.FromSeconds(30))
            {
                IReadOnlyList<int> started = TestProcessRegistry.StartedProcessIds;
                if (started.Count > countBefore)
                {
                    return started[started.Count - 1];
                }

                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
            }

            throw new TimeoutException("The helper did not register a started process within 30 seconds.");
        }

        private static async Task AssertGoneAsync(int processId, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (TestProcessRegistry.IsRunning(processId))
            {
                if (stopwatch.Elapsed > _GoneDeadline)
                {
                    throw new InvalidOperationException("Process " + processId + " that the helper started is still running " + _GoneDeadline.TotalSeconds + " s after cancellation or disposal.");
                }

                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }

        private static string CreateRoot(string scenario)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningHygiene", scenario + "." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDirectory);
            return rootDirectory;
        }

        private static void DeleteRoot(string rootDirectory)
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
}
