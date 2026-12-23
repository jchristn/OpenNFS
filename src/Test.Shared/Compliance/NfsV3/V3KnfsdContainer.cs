namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A Linux knfsd container for the NFSv3-family client compliance cases. The container is named
    /// onfs-comp-v3-knfsd-&lt;id&gt; and publishes MOUNT and NFS on 127.0.0.1 ports Docker chooses, read back with
    /// <c>docker port</c>. Fixed host ports failed on the Linux Docker engine when the next case started right after the
    /// previous container was removed ("port is already allocated"). When the
    /// environment variable ONFS_KNFSD_LOCK_DIR names a directory path, the container is held under that path as a
    /// cross-process lock (created with mkdir, removed on dispose) so concurrent runs do not start two kernel servers.
    /// </summary>
    internal sealed class V3KnfsdContainer : IAsyncDisposable
    {
        private const int ContainerMountPort = 20048;
        private const int ContainerNfsPort = 2049;

        /// <summary>The export path the image serves.</summary>
        internal const string ExportPath = "/export";

        private readonly string? _LockDirectory;

        private V3KnfsdContainer(string name, string? lockDirectory)
        {
            Name = name;
            _LockDirectory = lockDirectory;
        }

        /// <summary>
        /// Gets the skip reason for knfsd cases: null when privileged Docker is available, otherwise why not.
        /// </summary>
        internal static string? SkipReason => NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;

        /// <summary>Gets the container name.</summary>
        internal string Name { get; }

        /// <summary>Gets the host port MOUNT is published on, on 127.0.0.1.</summary>
        internal int MountPort { get; private set; }

        /// <summary>Gets the host port NFS is published on, on 127.0.0.1.</summary>
        internal int NfsPort { get; private set; }

        /// <summary>
        /// Starts the container and waits until MNT of <see cref="ExportPath"/> succeeds.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The running container.</returns>
        internal static async Task<V3KnfsdContainer> StartAsync(CancellationToken cancellationToken)
        {
            string? lockDirectory = Environment.GetEnvironmentVariable("ONFS_KNFSD_LOCK_DIR");
            if (!string.IsNullOrWhiteSpace(lockDirectory))
            {
                await AcquireAsync(lockDirectory, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                lockDirectory = null;
            }

            string name = "onfs-comp-v3-knfsd-" + Guid.NewGuid().ToString("N");
            V3KnfsdContainer container = new V3KnfsdContainer(name, lockDirectory);
            try
            {
                await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run",
                        "--detach",
                        "--name",
                        name,
                        "--privileged",
                        "--publish",
                        "127.0.0.1::" + ContainerMountPort.ToString(CultureInfo.InvariantCulture),
                        "--publish",
                        "127.0.0.1::" + ContainerNfsPort.ToString(CultureInfo.InvariantCulture),
                        "--tmpfs",
                        "/export:rw,mode=0777,size=16m",
                        DockerInteropImages.LinuxKnfsdServerImage,
                    },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(2)).ConfigureAwait(false);
                container.MountPort = await ReadPublishedPortAsync(name, ContainerMountPort, cancellationToken).ConfigureAwait(false);
                container.NfsPort = await ReadPublishedPortAsync(name, ContainerNfsPort, cancellationToken).ConfigureAwait(false);
                await container.WaitForMountAsync(cancellationToken).ConfigureAwait(false);
                return container;
            }
            catch
            {
                await container.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Builds a client for the container's listeners.
        /// </summary>
        /// <returns>The client, not yet connected.</returns>
        internal OpenNfsClient CreateClient()
        {
            return V3ClientScenario.Connect(NfsPort, MountPort);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await DockerContainerCleanup.RemoveAsync(Name).ConfigureAwait(false);
            if (_LockDirectory is not null)
            {
                try
                {
                    Directory.Delete(_LockDirectory);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    // The lock directory was already removed; nothing else holds it.
                }
            }
        }

        private static async Task AcquireAsync(string lockDirectory, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(30);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await TryMakeDirectoryAsync(lockDirectory, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (DateTimeOffset.UtcNow > deadline)
                {
                    throw new TimeoutException("Timed out waiting for the knfsd lock " + lockDirectory + ".");
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<int> ReadPublishedPortAsync(string name, int containerPort, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await DockerCli.RunCheckedAsync(
                new List<string> { "port", name, containerPort.ToString(CultureInfo.InvariantCulture) + "/tcp" },
                cancellationToken,
                timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);

            // One line per binding, for example "127.0.0.1:49153".
            string[] lines = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int index = 0; index < lines.Length; index++)
            {
                int colon = lines[index].LastIndexOf(':');
                if (colon >= 0
                    && int.TryParse(lines[index].AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
                    && port > 0)
                {
                    return port;
                }
            }

            throw new InvalidOperationException(
                "docker port did not report a host port for " + name + " " + containerPort.ToString(CultureInfo.InvariantCulture) + "/tcp: " + result.StandardOutput);
        }

        private static async Task<bool> TryMakeDirectoryAsync(string path, CancellationToken cancellationToken)
        {
            // mkdir(1) fails when the directory exists, which makes it an atomic test-and-set shared with shell users
            // of the same lock; Directory.CreateDirectory would succeed on an existing directory.
            ProcessStartInfo startInfo = new ProcessStartInfo("mkdir")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(path);
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("mkdir did not start.");
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }

        private async Task WaitForMountAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(90);
            Exception? last = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await using OpenNfsClient client = CreateClient();
                    await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                    OpenNfsMountV3Result mount = await client.Exports.MountV3Async(ExportPath, cancellationToken).ConfigureAwait(false);
                    if (mount.IsSuccess)
                    {
                        await client.Files.GetAttributesV3Async(mount.RootFileHandle.ToArray(), cancellationToken).ConfigureAwait(false);
                        return;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    last = exception;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            throw new TimeoutException("The knfsd container " + Name + " did not answer MNT " + ExportPath + " within 90 seconds.", last);
        }
    }
}
