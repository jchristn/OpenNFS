namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A long-lived, privileged Linux kernel NFS client container (<c>onfs-hard-stress-...</c>) from the stress image, with
    /// <c>stress.py</c> copied in. Commands run in it with <c>docker exec</c>, so one container can mount, run a workload,
    /// be inspected and unmount. Disposal force-unmounts every NFS mount (so a hung hard mount cannot keep the container
    /// alive) and removes the container.
    /// </summary>
    internal sealed class HardeningStressContainer : IAsyncDisposable
    {
        private HardeningStressContainer(string name)
        {
            Name = name;
        }

        internal string Name { get; }

        internal static async Task<HardeningStressContainer> StartAsync(string role, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(role);
            await HardeningStressEnvironment.EnsureClientImageAsync(cancellationToken).ConfigureAwait(false);

            HardeningStressContainer container = new HardeningStressContainer(
                HardeningStressEnvironment.NamePrefix + role + "-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            try
            {
                await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run", "--detach", "--name", container.Name, "--privileged",
                        "--add-host", "host.docker.internal:host-gateway",
                        "--label", "org.opennfs.test=hardening-stress",
                        HardeningStressEnvironment.ClientImage,
                        "mkdir -p /opt/onfs && exec sleep infinity",
                    },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(2)).ConfigureAwait(false);
                await container.ExecCheckedAsync("for i in $(seq 1 50); do [ -d /opt/onfs ] && exit 0; sleep 0.1; done; exit 1", TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string> { "cp", HardeningStressEnvironment.ScriptHostPath, container.Name + ":" + HardeningStressEnvironment.ContainerScriptPath },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            }
            catch
            {
                await container.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return container;
        }

        internal Task<DockerCommandResult> ExecAsync(string shellCommand, TimeSpan timeout, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(shellCommand);
            return DockerCli.RunAsync(
                new List<string> { "exec", Name, "/bin/bash", "-lc", shellCommand },
                cancellationToken,
                timeout: timeout);
        }

        internal async Task<DockerCommandResult> ExecCheckedAsync(string shellCommand, TimeSpan timeout, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await ExecAsync(shellCommand, timeout, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "In container " + Name + " the command '" + shellCommand + "' failed with exit code " + result.ExitCode + "."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + Tail(result.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + Tail(result.StandardError));
            }

            return result;
        }

        /// <summary>
        /// Runs a <c>stress.py</c> mode and fails unless it printed <c>RESULT OK</c>.
        /// </summary>
        internal async Task<string> RunWorkloadAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken)
        {
            DockerCommandResult result;
            try
            {
                result = await ExecAsync("python3 " + HardeningStressEnvironment.ContainerScriptPath + " " + arguments, timeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                string diagnostics = await DescribeHungTasksAsync().ConfigureAwait(false);
                throw new TimeoutException(
                    "stress.py " + arguments + " in " + Name + " did not finish within " + timeout + "." + Environment.NewLine + diagnostics,
                    exception);
            }

            if (result.ExitCode != 0 || !result.StandardOutput.Contains("RESULT OK", StringComparison.Ordinal))
            {
                string diagnostics = result.StandardOutput.Contains(" hung ", StringComparison.Ordinal)
                    ? Environment.NewLine + await DescribeHungTasksAsync().ConfigureAwait(false)
                    : string.Empty;
                throw new InvalidOperationException(
                    "stress.py " + arguments + " in " + Name + " failed (exit code " + result.ExitCode + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + Tail(result.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + Tail(result.StandardError)
                    + diagnostics);
            }

            return result.StandardOutput;
        }

        /// <summary>
        /// Returns the kernel stacks of processes in uninterruptible sleep and the RPC transport counters, for a hang report.
        /// </summary>
        internal async Task<string> DescribeHungTasksAsync()
        {
            try
            {
                DockerCommandResult result = await ExecAsync(
                    "for p in /proc/[0-9]*; do s=$(awk '{print $3}' $p/stat 2>/dev/null); if [ \"$s\" = D ]; then echo \"== $(cat $p/comm) $(basename $p)\"; cat $p/stack; fi; done; grep -E 'xprt|^device' /proc/self/mountstats",
                    TimeSpan.FromSeconds(30),
                    CancellationToken.None).ConfigureAwait(false);
                return "Hung tasks and transports:" + Environment.NewLine + Tail(result.StandardOutput);
            }
            catch (Exception exception)
            {
                return "Could not describe hung tasks: " + exception.Message;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                // umount -f aborts outstanding RPCs on a hard mount; -l detaches what is still busy.
                _ = await ExecAsync(
                    "for m in $(awk '$3 ~ /^nfs/ {print $2}' /proc/mounts | sort -r); do umount -f \"$m\" 2>/dev/null || umount -f -l \"$m\" 2>/dev/null; done; true",
                    TimeSpan.FromSeconds(60),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            await DockerContainerCleanup.RemoveAsync(Name).ConfigureAwait(false);
        }

        private static string Tail(string text)
        {
            const int Limit = 12000;
            if (string.IsNullOrEmpty(text) || text.Length <= Limit)
            {
                return text ?? string.Empty;
            }

            return "..." + text.Substring(text.Length - Limit);
        }
    }
}
