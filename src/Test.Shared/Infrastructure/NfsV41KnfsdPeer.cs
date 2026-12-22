namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A Linux kernel NFS server (knfsd) container on a private Docker network, used to self-check the
    /// NFSv4.1 interop harness against a known-good server. Peers join the same network and reach it by
    /// container name, so no host port is published.
    /// </summary>
    internal sealed class NfsV41KnfsdPeer : IAsyncDisposable
    {
        private NfsV41KnfsdPeer(string networkName, string containerName)
        {
            NetworkName = networkName;
            ContainerName = containerName;
        }

        internal string NetworkName { get; }

        internal string ContainerName { get; }

        internal NfsV41DockerTarget Target => new NfsV41DockerTarget(ContainerName, 2049, "/", NetworkName);

        internal static async Task<NfsV41KnfsdPeer> StartAsync(CancellationToken cancellationToken)
        {
            await NfsV41DockerImages.EnsureKnfsdAsync(cancellationToken).ConfigureAwait(false);

            string suffix = Guid.NewGuid().ToString("N");
            string networkName = "onfs-v41-net-" + suffix;
            string containerName = "onfs-v41-knfsd-" + suffix;
            await DockerCli.RunCheckedAsync(new List<string> { "network", "create", networkName }, cancellationToken).ConfigureAwait(false);
            NfsV41KnfsdPeer peer = new NfsV41KnfsdPeer(networkName, containerName);
            try
            {
                await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run", "--detach", "--name", containerName, "--network", networkName, "--privileged",
                        "--tmpfs", "/export:rw,mode=0777,size=512m",
                        NfsV41DockerImages.KnfsdImage,
                    },
                    cancellationToken).ConfigureAwait(false);

                // The entrypoint starts knfsd with a 10 second grace period; wait it out so the first OPENs
                // do not see NFS4ERR_GRACE.
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
                return peer;
            }
            catch
            {
                await peer.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            // Stop the kernel server while rpcbind in the container is still alive. Killing the container
            // first leaves the kernel unregistering from a dead rpcbind while holding the nfsd mutex, which
            // stalls every knfsd container on the Docker VM for several minutes.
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
        }
    }
}
