namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;

    /// <summary>
    /// An in-process OpenNFS application with every listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, NFSv4.1, NFSv4.2) on loopback
    /// ephemeral ports, for the hardening suites. Disposing stops every listener and deletes the export.
    /// </summary>
    internal sealed class HardeningRpcServer : IAsyncDisposable
    {
        private HardeningRpcServer(OpenNfsServerApplication application, string rootDirectory)
        {
            Application = application;
            RootDirectory = rootDirectory;
        }

        internal OpenNfsServerApplication Application { get; }

        internal string RootDirectory { get; }

        internal static async Task<HardeningRpcServer> StartAsync(
            CancellationToken cancellationToken,
            RpcServerLimits? limits = null,
            int maximumConnections = 256,
            bool singlePort = false)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Hardening", Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);
            await File.WriteAllTextAsync(Path.Combine(exportRoot, "hello.txt"), "hello", cancellationToken).ConfigureAwait(false);

            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("opennfs-hardening")
                .WithMaximumConnections(maximumConnections)
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/data", exportRoot)
                .UseLocalFileSystem();
            if (limits is not null)
            {
                builder.WithTransportLimits(limits);
            }

            OpenNfsServerApplication application = builder.BuildApplication(new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "127.0.0.1",
                EnableNfsV3 = true,
                EnableNfs40 = true,
                EnableNfs41 = true,
                EnableNfs42 = true,
                UseSingleNfsPort = singlePort,
                SingleNfsPort = 0,
                MountPort = 0,
                NfsPort = 0,
                Nfs40Port = 0,
                Nfs41Port = 0,
                Nfs42Port = 0,
                NlmPort = 0,
                NsmPort = 0,
            });

            try
            {
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await application.DisposeAsync().ConfigureAwait(false);
                EphemeralOpenNfsServer.DeleteDirectory(rootDirectory);
                throw;
            }

            return new HardeningRpcServer(application, rootDirectory);
        }

        /// <summary>
        /// Every listener as a target: name, port, the RPC program it serves, and a version it supports.
        /// </summary>
        internal IReadOnlyList<HardeningRpcTarget> Targets
        {
            get
            {
                return new List<HardeningRpcTarget>
                {
                    new HardeningRpcTarget("mount", Application.MountPort, 100005, 3, 0, 3),
                    new HardeningRpcTarget("nfs3", Application.NfsPort, 100003, 3, 3, 3),
                    new HardeningRpcTarget("nlm", Application.NlmPort, 100021, 4, 4, 4),
                    new HardeningRpcTarget("nsm", Application.NsmPort, 100024, 1, 1, 1),
                    new HardeningRpcTarget("nfs40", Application.Nfs40Port, 100003, 4, 4, 4),
                    new HardeningRpcTarget("nfs41", Application.Nfs41Port, 100003, 4, 4, 4),
                    new HardeningRpcTarget("nfs42", Application.Nfs42Port, 100003, 4, 4, 4),
                };
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Application.DisposeAsync().ConfigureAwait(false);
            EphemeralOpenNfsServer.DeleteDirectory(RootDirectory);
        }
    }
}
