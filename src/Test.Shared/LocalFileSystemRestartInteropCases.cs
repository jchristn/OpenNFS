namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Docker regression case: the Linux kernel NFSv4.0 client holds a file open, and a working directory, at a deep path
    /// of a <c>LocalNfsFileSystem</c> export while the server restarts with <see cref="DurableFileHandleProvider"/> on the
    /// same state directory and the same state store. The client reclaims its open with the file's handle (RFC 7530
    /// section 9.6.2, OPEN with CLAIM_PREVIOUS after PUTFH), which it cannot look up again, so the handle must still
    /// resolve (RFC 7530 section 4.2.2); with a volatile handle the reclaim fails and the open file gives I/O errors.
    /// </summary>
    internal static class LocalFileSystemRestartInteropCases
    {
        private const int NfsPort = 21312;
        private const string ContainerPrefix = "onfs-state-";
        private const string ExistingFile = "existing-file-with-a-long-name.txt";
        private const string ExistingContent = "existing-content";
        private const string ClientDirectory = "/mnt/o/first-level-directory/second-level-directory";
        private static readonly TimeSpan HolderTimeout = TimeSpan.FromMinutes(4);
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan GracePeriod = TimeSpan.FromSeconds(15);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            DockerInteropEnvironmentProbe probe = DockerInteropEnvironmentProbe.Current;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "LinuxV40ClientKeepsDeepWorkingDirectoryAcrossServerRestart",
                    displayName: "Linux kernel NFSv4.0 client: a working directory at a deep LocalNfsFileSystem path keeps working across a server restart with DurableFileHandleProvider",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: probe.SkipReason,
                    executeAsync: KeepsWorkingDirectoryAsync),
            };
        }

        private static async Task KeepsWorkingDirectoryAsync(CancellationToken cancellationToken)
        {
            string runId = Guid.NewGuid().ToString("N");
            string scratchRoot = Path.Combine(Path.GetTempPath(), "OpenNFS.Tests", ContainerPrefix + runId);
            string exportRoot = Path.Combine(scratchRoot, "export-with-a-long-enough-name");
            string stateDirectory = Path.Combine(scratchRoot, "handle-state");
            string deepDirectory = Path.Combine(exportRoot, "first-level-directory", "second-level-directory");
            string containerName = ContainerPrefix + "restart-" + runId.Substring(0, 12);
            Directory.CreateDirectory(deepDirectory);
            await File.WriteAllTextAsync(Path.Combine(deepDirectory, ExistingFile), ExistingContent, cancellationToken).ConfigureAwait(false);

            try
            {
                await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
                _ = await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run", "-d", "--rm", "--name", containerName, "--privileged",
                        "--add-host", "host.docker.internal:host-gateway",
                        DockerInteropImages.LinuxNfsClientImage, "sleep 600",
                    },
                    cancellationToken).ConfigureAwait(false);

                InMemoryNfsStateStore store = new InMemoryNfsStateStore();
                string instanceId = "restart-" + runId.Substring(0, 12);
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(stateDirectory))
                {
                    await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(CreateServer(exportRoot, provider, store, instanceId), "0.0.0.0", NfsPort);
                    await ExecAsync(containerName, BuildStartScript(), "mount and start the holder", cancellationToken).ConfigureAwait(false);
                    await WaitForFileAsync(containerName, "/tmp/ready", cancellationToken).ConfigureAwait(false);
                }

                // The first server is gone; the holder's working directory now names a handle the old process issued.
                using (DurableFileHandleProvider restarted = new DurableFileHandleProvider(stateDirectory))
                {
                    _ = await new NfsClusterGraceCoordinator(store).ReportInstanceRestartedAsync(instanceId, GracePeriod, cancellationToken).ConfigureAwait(false);
                    await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(CreateServer(exportRoot, restarted, store, instanceId), "0.0.0.0", NfsPort);
                    await ExecAsync(containerName, "touch /tmp/go", "release the holder", cancellationToken).ConfigureAwait(false);
                    await WaitForFileAsync(containerName, "/tmp/done", cancellationToken).ConfigureAwait(false);
                    DockerCommandResult log = await DockerCli.RunAsync(new List<string> { "exec", containerName, "cat", "/tmp/hold.log" }, cancellationToken).ConfigureAwait(false);
                    string transcript = " holder: " + log.StandardOutput.Replace("\n", " | ", StringComparison.Ordinal);
                    if (!log.StandardOutput.Contains("HOLD-DONE", StringComparison.Ordinal) || log.StandardOutput.Contains("HOLD-ERROR", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("The Linux client lost its open file or working directory across the server restart." + transcript);
                    }

                    string existing = await File.ReadAllTextAsync(Path.Combine(deepDirectory, ExistingFile), cancellationToken).ConfigureAwait(false);
                    if (existing != ExistingContent + "-after-restart")
                    {
                        throw new InvalidOperationException("The write through the file held open across the restart is not on the host; found '" + existing + "'." + transcript);
                    }

                    string renamed = Path.Combine(deepDirectory, "renamed-after-restart.txt");
                    if (!File.Exists(renamed) || await File.ReadAllTextAsync(renamed, cancellationToken).ConfigureAwait(false) != "after-restart")
                    {
                        throw new InvalidOperationException("The file the client created and renamed after the restart is not on the host." + transcript);
                    }

                    await ExecAsync(containerName, "umount /mnt/o", "unmount", cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
                try
                {
                    Directory.Delete(scratchRoot, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        private static OpenNfsServer CreateServer(string exportRoot, DurableFileHandleProvider provider, INfsStateStore store, string instanceId)
        {
            NfsStateSettings state = new NfsStateSettings
            {
                Store = store,
                InstanceId = instanceId,
                GracePeriod = GracePeriod,
            };
            return new OpenNfsServerBuilder()
                .UseLocalFileSystem()
                .UseFileHandleProvider(provider)
                .UseStateSettings(state)
                .WithListenerAddress("0.0.0.0")
                .AddExport("/", exportRoot)
                .Build();
        }

        private static string BuildStartScript()
        {
            string holder = string.Concat(
                "import os, time\n",
                "os.chdir('", ClientDirectory, "')\n",
                "held = open('", ExistingFile, "', 'r+b')\n",
                "print('BEFORE', held.read(), sorted(os.listdir('.')), flush=True)\n",
                "open('/tmp/ready', 'w').close()\n",
                "while not os.path.exists('/tmp/go'):\n",
                "    time.sleep(0.2)\n",
                "try:\n",
                "    held.seek(0)\n",
                "    before = held.read()\n",
                "    held.write(b'-after-restart')\n",
                "    held.flush()\n",
                "    os.fsync(held.fileno())\n",
                "    held.close()\n",
                "    os.stat('.')\n",
                "    names = sorted(os.listdir('.'))\n",
                "    data = open('", ExistingFile, "').read()\n",
                "    with open('created-after-restart.txt', 'w') as f:\n",
                "        f.write('after-restart')\n",
                "    os.rename('created-after-restart.txt', 'renamed-after-restart.txt')\n",
                "    print('AFTER', before, data, names, flush=True)\n",
                "    print('HOLD-DONE', flush=True)\n",
                "except Exception as error:\n",
                "    print('HOLD-ERROR', repr(error), flush=True)\n",
                "open('/tmp/done', 'w').close()\n");
            return string.Concat(
                "set -eu; mkdir -p /mnt/o; ",
                "mount -t nfs4 -o vers=4.0,minorversion=0,port=", NfsPort.ToString(CultureInfo.InvariantCulture),
                ",hard,timeo=30 host.docker.internal:/ /mnt/o; ",
                "cat > /tmp/hold.py <<'PY'\n", holder, "PY\n",
                "setsid nohup python3 /tmp/hold.py > /tmp/hold.log 2>&1 < /dev/null &");
        }

        private static async Task ExecAsync(string containerName, string script, string what, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await DockerCli.RunAsync(new List<string> { "exec", containerName, "sh", "-c", script }, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException("The container step '" + what + "' failed with exit code " + result.ExitCode + ". stdout: " + result.StandardOutput + " stderr: " + result.StandardError);
            }
        }

        private static async Task WaitForFileAsync(string containerName, string path, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow + HolderTimeout;
            while (DateTimeOffset.UtcNow < deadline)
            {
                DockerCommandResult probe = await DockerCli.RunAsync(new List<string> { "exec", containerName, "test", "-e", path }, cancellationToken).ConfigureAwait(false);
                if (probe.ExitCode == 0)
                {
                    return;
                }

                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }

            DockerCommandResult log = await DockerCli.RunAsync(new List<string> { "exec", containerName, "cat", "/tmp/hold.log" }, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("The holder in the container did not reach " + path + " in time. holder: " + log.StandardOutput + " " + log.StandardError);
        }
    }
}
