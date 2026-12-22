namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A Linux kernel NFS server (knfsd) container on a private Docker network, the reference server of the
    /// conformance harness self-checks. Peers join the network and reach it by container name; no host port is
    /// published. Only one knfsd runs at a time across processes: the peer holds a lock directory
    /// (<c>OPENNFS_KNFSD_LOCK_DIRECTORY</c>, default <c>onfs-knfsd.lock</c> in the temporary directory) while it runs.
    /// </summary>
    internal sealed class ConformanceKnfsdPeer : IAsyncDisposable
    {
        /// <summary>Environment variable naming the lock directory that serializes knfsd containers.</summary>
        internal const string LockDirectoryVariable = "OPENNFS_KNFSD_LOCK_DIRECTORY";

        private static readonly TimeSpan _LockWait = TimeSpan.FromMinutes(30);

        private readonly string _LockDirectory;

        private ConformanceKnfsdPeer(string networkName, string containerName, string lockDirectory)
        {
            NetworkName = networkName;
            ContainerName = containerName;
            _LockDirectory = lockDirectory;
        }

        /// <summary>Gets the private network name.</summary>
        internal string NetworkName { get; }

        /// <summary>Gets the container name, which is also its host name on the network.</summary>
        internal string ContainerName { get; }

        /// <summary>Gets the NFSv3 export path (the NFSv4 path is <c>/</c>, the export has <c>fsid=0</c>).</summary>
        internal string V3ExportPath => "/export";

        /// <summary>
        /// Starts knfsd and waits out its 10 second grace period.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The running peer.</returns>
        internal static async Task<ConformanceKnfsdPeer> StartAsync(CancellationToken cancellationToken)
        {
            await NfsV41DockerImages.EnsureKnfsdAsync(cancellationToken).ConfigureAwait(false);
            string lockDirectory = Environment.GetEnvironmentVariable(LockDirectoryVariable) ?? Path.Combine(Path.GetTempPath(), "onfs-knfsd.lock");
            await AcquireLockAsync(lockDirectory, cancellationToken).ConfigureAwait(false);

            string suffix = Guid.NewGuid().ToString("N");
            ConformanceKnfsdPeer peer = new ConformanceKnfsdPeer("onfs-comp-conf-net-" + suffix, "onfs-comp-conf-knfsd-" + suffix, lockDirectory);
            try
            {
                await DockerCli.RunCheckedAsync(new List<string> { "network", "create", peer.NetworkName }, cancellationToken).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run", "--detach", "--name", peer.ContainerName, "--network", peer.NetworkName, "--privileged",
                        "--tmpfs", "/export:rw,mode=0777,size=1g",
                        NfsV41DockerImages.KnfsdImage,
                    },
                    cancellationToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
                return peer;
            }
            catch
            {
                await peer.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            // Stop the kernel server while rpcbind in the container is still alive (see NfsV41KnfsdPeer).
            try
            {
                _ = await DockerCli.RunAsync(
                    new List<string> { "exec", ContainerName, "sh", "-c", "rpc.nfsd 0; exportfs -au" },
                    CancellationToken.None,
                    timeout: TimeSpan.FromMinutes(2)).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            await DockerContainerCleanup.RemoveAsync(ContainerName).ConfigureAwait(false);
            try
            {
                _ = await DockerCli.RunAsync(new List<string> { "network", "rm", NetworkName }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            try
            {
                Directory.Delete(_LockDirectory);
            }
            catch (IOException)
            {
            }
        }

        private static async Task AcquireLockAsync(string lockDirectory, CancellationToken cancellationToken)
        {
            DateTime deadline = DateTime.UtcNow + _LockWait;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await TryMakeDirectoryAsync(lockDirectory, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("Another knfsd container held " + lockDirectory + " for more than " + _LockWait.TotalMinutes + " minutes.");
                }

                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<bool> TryMakeDirectoryAsync(string directory, CancellationToken cancellationToken)
        {
            // mkdir(1) fails when the directory exists, which makes it a lock shared with shell scripts.
            ProcessStartInfo startInfo = new ProcessStartInfo("mkdir")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            startInfo.ArgumentList.Add(directory);
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
    }
}
