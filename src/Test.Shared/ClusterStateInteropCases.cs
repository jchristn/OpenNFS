namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Docker case: two Linux kernel NFSv4.0 clients in two containers, each mounted through a different OpenNFS
    /// instance. The instances serve one shared file system object (shared storage) and an <see cref="InMemoryNfsStateStore"/> but have separate
    /// host lock managers, so the second client's refusal can only come from the shared store.
    /// </summary>
    internal static class ClusterStateInteropCases
    {
        private const string ContainerPrefix = "onfs-state-";
        private const int FirstInstancePort = 21301;
        private const int SecondInstancePort = 21302;
        private const string ExportSourceRoot = @"C:\clusterexport";
        private const string LockFileName = "cluster-lock.bin";
        private const string ReleaseFlagName = "cluster-release.flag";
        private static readonly TimeSpan HolderReadyTimeout = TimeSpan.FromSeconds(90);
        private static readonly TimeSpan ContenderTimeout = TimeSpan.FromSeconds(150);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            DockerInteropEnvironmentProbe probe = DockerInteropEnvironmentProbe.Current;
            string? skipReason = probe.IsAvailable ? GetPrivilegedSkipReason() : probe.SkipReason;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: "ClusterStateSuites",
                    caseId: "LinuxClientsOnTwoInstancesShareFcntlLocks",
                    displayName: "Two Linux kernel NFSv4.0 clients on two OpenNFS instances: an fcntl lock held through one instance refuses the other until released",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: LinuxClientsOnTwoInstancesShareFcntlLocksAsync),
            };
        }

        private static string? GetPrivilegedSkipReason()
        {
            try
            {
                DockerCommandResult result = DockerCli.RunAsync(
                    new List<string> { "info", "--format", "{{json .SecurityOptions}}" },
                    CancellationToken.None,
                    timeout: TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                if (result.ExitCode != 0)
                {
                    return "docker info failed, so privileged containers cannot be confirmed.";
                }

                if (result.StandardOutput.Contains("rootless", StringComparison.OrdinalIgnoreCase))
                {
                    return "Docker runs rootless; the Linux kernel NFS client needs a privileged container that can mount.";
                }

                return null;
            }
            catch (Exception exception)
            {
                return "Docker is unavailable to the cluster interop case: " + exception.Message;
            }
        }

        private static async Task LinuxClientsOnTwoInstancesShareFcntlLocksAsync(CancellationToken cancellationToken)
        {
            string runId = Guid.NewGuid().ToString("N").Substring(0, 12);
            string holderName = ContainerPrefix + "holder-" + runId;
            string contenderName = ContainerPrefix + "contender-" + runId;
            CapabilityAwareDictionaryNfsFileSystem sharedData = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [ExportSourceRoot] = NfsPathKind.Directory,
                    [ExportSourceRoot + "\\" + LockFileName] = NfsPathKind.File,
                });
            await sharedData.WriteFileAsync(
                new NfsWriteFileRequest(ExportSourceRoot + "\\" + LockFileName, 0UL, new byte[64], NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);

            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            try
            {
                await using OpenNfsTcpNfs40ServerHost firstHost = OpenNfsTcpNfs40ServerHost.Start(CreateInstance(store, "instance-1", sharedData), "0.0.0.0", FirstInstancePort);
                await using OpenNfsTcpNfs40ServerHost secondHost = OpenNfsTcpNfs40ServerHost.Start(CreateInstance(store, "instance-2", sharedData), "0.0.0.0", SecondInstancePort);
                await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);

                DockerCommandResult started = await DockerCli.RunAsync(
                    CreateRunArguments(holderName, detached: true, CreateHolderCommand(FirstInstancePort)),
                    cancellationToken).ConfigureAwait(false);
                if (started.ExitCode != 0)
                {
                    throw new InvalidOperationException("The holder container did not start." + Environment.NewLine + started.StandardError);
                }

                string holderLog = await WaitForLogAsync(holderName, "HOLDER-LOCKED", cancellationToken).ConfigureAwait(false);
                if (store.LockCount != 1)
                {
                    throw new InvalidOperationException("The holder's fcntl lock should be recorded once in the shared store, found " + store.LockCount + "." + Environment.NewLine + holderLog);
                }

                DockerCommandResult contenderStarted = await DockerCli.RunAsync(
                    CreateRunArguments(contenderName, detached: true, CreateContenderCommand(SecondInstancePort)),
                    cancellationToken).ConfigureAwait(false);
                if (contenderStarted.ExitCode != 0)
                {
                    throw new InvalidOperationException("The contender container did not start." + Environment.NewLine + contenderStarted.StandardError);
                }

                int contenderExitCode = await WaitForExitAsync(contenderName, cancellationToken).ConfigureAwait(false);
                DockerCommandResult contender = await DockerCli.RunAsync(new List<string> { "logs", contenderName }, cancellationToken).ConfigureAwait(false);
                DockerCommandResult holderLogs = await DockerCli.RunAsync(new List<string> { "logs", holderName }, cancellationToken).ConfigureAwait(false);
                string transcript = "contender stdout:" + Environment.NewLine + contender.StandardOutput
                    + Environment.NewLine + "contender stderr:" + Environment.NewLine + contender.StandardError
                    + Environment.NewLine + "holder:" + Environment.NewLine + holderLogs.StandardOutput + holderLogs.StandardError;
                if (contenderExitCode != 0
                    || !contender.StandardOutput.Contains("CONTENDER-REFUSED", StringComparison.Ordinal)
                    || !contender.StandardOutput.Contains("CONTENDER-GRANTED-AFTER-RELEASE", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The second client must be refused while the first holds the lock, then granted after release." + " " + transcript.Replace(Environment.NewLine, " | ", StringComparison.Ordinal));
                }
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(contenderName).ConfigureAwait(false);
                await DockerContainerCleanup.RemoveAsync(holderName).ConfigureAwait(false);
            }
        }

        private static OpenNfsServer CreateInstance(InMemoryNfsStateStore store, string instanceId, CapabilityAwareDictionaryNfsFileSystem sharedData)
        {
            CapabilityAwareDictionaryNfsFileSystem lockProvider = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase));
            return new OpenNfsServerBuilder()
                .UseFileSystem(sharedData)
                .UseLocking(lockProvider)
                .UseIdMapper(new TestNfsIdMapper("cluster-owner@example.test", "cluster-group@example.test"))
                .UseAttributeMutation(new DictionaryNfsAttributeMutation(sharedData))
                .WithListenerAddress("0.0.0.0")
                .AddExport("/", ExportSourceRoot)
                .UseStateSettings(new NfsStateSettings { Store = store, InstanceId = instanceId })
                .Build();
        }

        private static List<string> CreateRunArguments(string containerName, bool detached, string shellCommand)
        {
            List<string> arguments = new List<string> { "run" };
            if (detached)
            {
                arguments.Add("--detach");
            }

            arguments.AddRange(new[]
            {
                "--name",
                containerName,
                "--hostname",
                containerName,
                "--privileged",
                "--add-host",
                "host.docker.internal:host-gateway",
                DockerInteropImages.LinuxNfsClientImage,
                shellCommand,
            });
            return arguments;
        }

        private static string CreateMountCommand(int port)
        {
            return "set -eu; mkdir -p /mnt/o; mount -t nfs4 -o vers=4.0,minorversion=0,port="
                + port.ToString(CultureInfo.InvariantCulture)
                + ",soft,timeo=30,retrans=3,lookupcache=none,actimeo=0 host.docker.internal:/ /mnt/o; ";
        }

        private static string CreateHolderCommand(int port)
        {
            StringBuilder script = new StringBuilder();
            script.Append("import fcntl, os, sys, time\n");
            script.Append("f = open('/mnt/o/" + LockFileName + "', 'r+b')\n");
            script.Append("fcntl.lockf(f, fcntl.LOCK_EX | fcntl.LOCK_NB, 32, 0)\n");
            script.Append("print('HOLDER-LOCKED', flush=True)\n");
            script.Append("for attempt in range(120):\n");
            script.Append("    if os.path.exists('/mnt/o/" + ReleaseFlagName + "'):\n");
            script.Append("        break\n");
            script.Append("    time.sleep(1)\n");
            script.Append("fcntl.lockf(f, fcntl.LOCK_UN, 32, 0)\n");
            script.Append("f.close()\n");
            script.Append("print('HOLDER-RELEASED', flush=True)\n");
            script.Append("time.sleep(5)\n");
            return CreateMountCommand(port) + WritePython(script.ToString()) + "python3 /tmp/s.py; umount /mnt/o";
        }

        private static string CreateContenderCommand(int port)
        {
            StringBuilder script = new StringBuilder();
            script.Append("import errno, fcntl, sys, time\n");
            script.Append("f = open('/mnt/o/" + LockFileName + "', 'r+b')\n");
            script.Append("try:\n");
            script.Append("    fcntl.lockf(f, fcntl.LOCK_EX | fcntl.LOCK_NB, 8, 8)\n");
            script.Append("    print('CONTENDER-GRANTED-WHILE-HELD', flush=True)\n");
            script.Append("    sys.exit(3)\n");
            script.Append("except OSError as error:\n");
            script.Append("    if error.errno not in (errno.EAGAIN, errno.EACCES):\n");
            script.Append("        raise\n");
            script.Append("    print('CONTENDER-REFUSED errno=%d' % error.errno, flush=True)\n");
            script.Append("open('/mnt/o/" + ReleaseFlagName + "', 'w').close()\n");
            script.Append("for attempt in range(60):\n");
            script.Append("    try:\n");
            script.Append("        fcntl.lockf(f, fcntl.LOCK_EX | fcntl.LOCK_NB, 8, 8)\n");
            script.Append("        print('CONTENDER-GRANTED-AFTER-RELEASE', flush=True)\n");
            script.Append("        fcntl.lockf(f, fcntl.LOCK_UN, 8, 8)\n");
            script.Append("        f.close()\n");
            script.Append("        sys.exit(0)\n");
            script.Append("    except OSError:\n");
            script.Append("        time.sleep(1)\n");
            script.Append("print('CONTENDER-NEVER-GRANTED', flush=True)\n");
            script.Append("sys.exit(4)\n");
            return CreateMountCommand(port) + WritePython(script.ToString()) + "python3 /tmp/s.py; umount /mnt/o";
        }

        private static string WritePython(string script)
        {
            return "echo " + Convert.ToBase64String(Encoding.UTF8.GetBytes(script)) + " | base64 -d > /tmp/s.py; ";
        }

        private static async Task<int> WaitForExitAsync(string containerName, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.Add(ContenderTimeout);
            while (DateTimeOffset.UtcNow < deadline)
            {
                DockerCommandResult state = await DockerCli.RunAsync(
                    new List<string> { "inspect", "--format", "{{.State.Running}}|{{.State.ExitCode}}", containerName },
                    cancellationToken).ConfigureAwait(false);
                string[] parts = state.StandardOutput.Trim().Split('|');
                if (parts.Length == 2 && parts[0].Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    return int.Parse(parts[1], CultureInfo.InvariantCulture);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }

            return -1;
        }

        private static async Task<string> WaitForLogAsync(string containerName, string marker, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.Add(HolderReadyTimeout);
            string lastLog = string.Empty;
            while (DateTimeOffset.UtcNow < deadline)
            {
                DockerCommandResult logs = await DockerCli.RunAsync(new List<string> { "logs", containerName }, cancellationToken).ConfigureAwait(false);
                lastLog = logs.StandardOutput + logs.StandardError;
                if (logs.StandardOutput.Contains(marker, StringComparison.Ordinal))
                {
                    return lastLog;
                }

                DockerCommandResult state = await DockerCli.RunAsync(
                    new List<string> { "inspect", "--format", "{{.State.Running}}", containerName },
                    cancellationToken).ConfigureAwait(false);
                if (!state.StandardOutput.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The holder container exited before taking its lock: " + lastLog.Replace(Environment.NewLine, " | ", StringComparison.Ordinal));
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException("The holder container did not report '" + marker + "' in time." + Environment.NewLine + lastLog);
        }
    }
}
