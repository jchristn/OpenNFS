namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A Linux kernel NFS server (knfsd) in a privileged Docker container, published on a loopback host port in
    /// 21345-21359 and named <c>onfs-comp-v41-knfsd-*</c>, used as the reference server for NFSv4.1 client compliance
    /// cases. Holds <see cref="NfsV41KnfsdLock"/> while it runs. Dispose removes the container and releases the lock.
    /// </summary>
    internal sealed class NfsV41KnfsdPeer : IAsyncDisposable
    {
        private const int FirstPort = 21345;
        private const int LastPort = 21359;

        private readonly NfsV41KnfsdLock _Lock;

        private NfsV41KnfsdPeer(string containerName, int port, NfsV41KnfsdLock heldLock)
        {
            ContainerName = containerName;
            Port = port;
            _Lock = heldLock;
        }

        /// <summary>Gets the container name.</summary>
        internal string ContainerName { get; }

        /// <summary>Gets the loopback port of the NFS service.</summary>
        internal int Port { get; }

        /// <summary>Gets why the peer cannot run here, or null when it can.</summary>
        internal static string? SkipReason => NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;

        /// <summary>Starts knfsd and waits until it answers NFSv4.1 EXCHANGE_ID.</summary>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The running peer.</returns>
        internal static async Task<NfsV41KnfsdPeer> StartAsync(CancellationToken cancellationToken)
        {
            NfsV41KnfsdLock heldLock = await NfsV41KnfsdLock.AcquireAsync(TimeSpan.FromMinutes(30), cancellationToken).ConfigureAwait(false);
            try
            {
                await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
                string lastError = string.Empty;
                for (int port = FirstPort; port <= LastPort; port++)
                {
                    string name = "onfs-comp-v41-knfsd-" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    DockerCommandResult run = await DockerCli.RunAsync(
                        new List<string>
                        {
                            "run", "--detach", "--name", name, "--privileged",
                            "--publish", "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + ":2049",
                            "--tmpfs", "/export:rw,mode=0777,size=16m",
                            DockerInteropImages.LinuxKnfsdServerImage,
                        },
                        cancellationToken,
                        TimeSpan.FromMinutes(2)).ConfigureAwait(false);
                    if (run.ExitCode != 0)
                    {
                        lastError = run.StandardError;
                        await DockerContainerCleanup.RemoveAsync(name).ConfigureAwait(false);
                        continue;
                    }

                    NfsV41KnfsdPeer peer = new NfsV41KnfsdPeer(name, port, heldLock);
                    try
                    {
                        await peer.WaitReadyAsync(cancellationToken).ConfigureAwait(false);
                        return peer;
                    }
                    catch
                    {
                        await DockerContainerCleanup.RemoveAsync(name).ConfigureAwait(false);
                        throw;
                    }
                }

                throw new InvalidOperationException("No host port in " + FirstPort + "-" + LastPort + " could be published for knfsd: " + lastError);
            }
            catch
            {
                heldLock.Dispose();
                throw;
            }
        }

        private async Task WaitReadyAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(2);
            Exception? last = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    await using Nfs41WireTestClient probe = await Nfs41WireTestClient.ConnectAsync(Port, cancellationToken).ConfigureAwait(false);
                    EXCHANGE_ID4resok exchange = await probe.ExchangeIdAsync(Encoding.ASCII.GetBytes("onfs-comp-v41-probe"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
                    if (exchange.eir_clientid is not null)
                    {
                        return;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    last = exception;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException("knfsd in '" + ContainerName + "' did not answer NFSv4.1 EXCHANGE_ID within two minutes.", last);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            try
            {
                await DockerContainerCleanup.RemoveAsync(ContainerName).ConfigureAwait(false);
            }
            finally
            {
                _Lock.Dispose();
            }
        }
    }
}
