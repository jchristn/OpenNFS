namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Docker case: two Linux kernel NFSv4.1 clients in two containers mount one OpenNFS server with delegations enabled.
    /// The first reads a file and holds a read delegation, so it serves later reads from its cache without asking the
    /// server; the second client's write must recall that delegation (RFC 8881 10.4.4) before it proceeds, and the first
    /// client then reads the new data.
    /// </summary>
    internal static class DelegationLinuxInteropCases
    {
        private const string ContainerPrefix = "onfs-deleg-";
        private const string FileName = "coherence.txt";
        private const string FirstContent = "version-1-from-host";
        private const string SecondContent = "version-2-from-client-b";
        private const int FirstListenerPort = 23100;
        private const int LastListenerPort = 23149;
        private static readonly TimeSpan _StepTimeout = TimeSpan.FromSeconds(90);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            string? skipReason = NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "DelegationSuites",
                    caseId: "LinuxKernelClientsReadDelegationRecalledByWrite",
                    displayName: "Two Linux kernel vers=4.1 clients: the first holds a read delegation and reads from its cache; the second client's write recalls it over the backchannel (CB_RECALL, DELEGRETURN), and the first client then reads the new data",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: ReadDelegationRecalledByWriteAsync),
            };
        }

        private static async Task ReadDelegationRecalledByWriteAsync(CancellationToken cancellationToken)
        {
            string runId = Guid.NewGuid().ToString("N").Substring(0, 12);
            string readerName = ContainerPrefix + "reader-" + runId;
            string writerName = ContainerPrefix + "writer-" + runId;
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.DelegationInterop", runId);
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);
            File.WriteAllText(Path.Combine(exportRoot, FileName), FirstContent);
            RecordingNfsDelegations recorder = new RecordingNfsDelegations();
            try
            {
                int port = AllocatePort();
                await using OpenNfsServerApplication application = new OpenNfsServerBuilder()
                    .WithServerName("onfs-deleg-interop")
                    .UseLocalFileSystem()
                    .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                    .AddExport("/export", exportRoot)
                    .UseDelegations(recorder)
                    .UseDelegationSettings(new NfsDelegationSettings { Enabled = true })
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
                await NfsV41DockerImages.EnsureLinuxClientAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await StartClientAsync(readerName, port, cancellationToken).ConfigureAwait(false);
                    await StartClientAsync(writerName, port, cancellationToken).ConfigureAwait(false);
                    await RunStepsAsync(readerName, writerName, exportRoot, recorder, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    // Unmount and remove the clients while the server still answers: a kernel client with a hard mount of
                    // a server that is gone cannot be stopped.
                    await UnmountAsync(readerName).ConfigureAwait(false);
                    await UnmountAsync(writerName).ConfigureAwait(false);
                    await DockerContainerCleanup.RemoveAsync(readerName).ConfigureAwait(false);
                    await DockerContainerCleanup.RemoveAsync(writerName).ConfigureAwait(false);
                }
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(readerName).ConfigureAwait(false);
                await DockerContainerCleanup.RemoveAsync(writerName).ConfigureAwait(false);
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

        private static async Task RunStepsAsync(string readerName, string writerName, string exportRoot, RecordingNfsDelegations recorder, CancellationToken cancellationToken)
        {

            // The server grants once the backchannel answered CB_NULL; read until the reader holds a delegation.
            ulong? reader = null;
            DateTimeOffset deadline = DateTimeOffset.UtcNow + _StepTimeout;
            while (reader is null)
            {
                string first = await ExecAsync(readerName, "cat /mnt/o/" + FileName, cancellationToken).ConfigureAwait(false);
                Require(first == FirstContent, "The reader reads the original content, got '" + first + "'.", recorder);
                reader = recorder.FirstReadGrantClient();
                if (reader is null)
                {
                    Require(DateTimeOffset.UtcNow < deadline, "The reader was never granted a read delegation.", recorder);
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
            }

            string cached = await ExecAsync(readerName, "cat /mnt/o/" + FileName, cancellationToken).ConfigureAwait(false);
            Require(cached == FirstContent, "The reader reads again under its delegation, got '" + cached + "'.", recorder);

            string written = await ExecAsync(writerName, "printf '%s' '" + SecondContent + "' > /mnt/o/" + FileName + " && sync && echo WRITTEN", cancellationToken).ConfigureAwait(false);
            Require(written == "WRITTEN", "The writer's write completes, got '" + written + "'.", recorder);
            Require(File.ReadAllText(Path.Combine(exportRoot, FileName)) == SecondContent, "The server's file holds the writer's data.", recorder);
            Require(recorder.RecallsOf(reader.Value) > 0, "The writer's OPEN for write recalled the reader's read delegation.", recorder);
            Require(recorder.ReturnsOf(reader.Value) > 0, "The reader returned its delegation with DELEGRETURN.", recorder);

            string after = await ExecAsync(readerName, "cat /mnt/o/" + FileName, cancellationToken).ConfigureAwait(false);
            Require(after == SecondContent, "After the recall the reader sees the writer's data, got '" + after + "'.", recorder);
        }

        private static async Task UnmountAsync(string containerName)
        {
            try
            {
                _ = await DockerCli.RunAsync(
                    new List<string> { "exec", containerName, "sh", "-c", "umount -f /mnt/o || umount -l /mnt/o || true" },
                    CancellationToken.None,
                    timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
            }
            catch (TimeoutException)
            {
            }
        }

        private static async Task StartClientAsync(string containerName, int port, CancellationToken cancellationToken)
        {
            string command = "set -eu; mkdir -p /mnt/o; mount -t nfs4 -o vers=4.1,proto=tcp,port="
                + port.ToString(CultureInfo.InvariantCulture)
                + ",hard,timeo=600 host.docker.internal:/ /mnt/o; echo MOUNTED; sleep 900";
            await DockerCli.RunCheckedAsync(
                new List<string>
                {
                    "run", "--detach", "--name", containerName, "--hostname", containerName, "--privileged",
                    "--add-host", "host.docker.internal:host-gateway", NfsV41DockerImages.LinuxClientImage, command,
                },
                cancellationToken,
                timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            DateTimeOffset deadline = DateTimeOffset.UtcNow + _StepTimeout;
            while (true)
            {
                DockerCommandResult logs = await DockerCli.RunAsync(new List<string> { "logs", containerName }, cancellationToken).ConfigureAwait(false);
                if (logs.StandardOutput.Contains("MOUNTED", StringComparison.Ordinal))
                {
                    return;
                }

                DockerCommandResult state = await DockerCli.RunAsync(new List<string> { "inspect", "--format", "{{.State.Running}}", containerName }, cancellationToken).ConfigureAwait(false);
                if (!state.StandardOutput.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || DateTimeOffset.UtcNow > deadline)
                {
                    throw new InvalidOperationException(containerName + " did not mount: " + logs.StandardOutput + logs.StandardError);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<string> ExecAsync(string containerName, string shellCommand, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await DockerCli.RunAsync(
                new List<string> { "exec", containerName, "sh", "-c", shellCommand },
                cancellationToken,
                timeout: _StepTimeout).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(containerName + ": '" + shellCommand + "' failed with exit code " + result.ExitCode + ": " + result.StandardOutput + result.StandardError);
            }

            return result.StandardOutput.Trim();
        }

        private static void Require(bool condition, string message, RecordingNfsDelegations recorder)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message + " Delegation events: " + string.Join("; ", recorder.Events));
            }
        }

        private static int AllocatePort()
        {
            for (int port = FirstListenerPort; port <= LastListenerPort; port++)
            {
                TcpListener probe = new TcpListener(IPAddress.Loopback, port);
                try
                {
                    probe.Start();
                    return port;
                }
                catch (SocketException)
                {
                }
                finally
                {
                    probe.Stop();
                }
            }

            throw new InvalidOperationException("No free TCP port in the delegation interop range " + FirstListenerPort + "-" + LastListenerPort + ".");
        }
    }
}
