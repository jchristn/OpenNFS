namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileHandles;

    /// <summary>
    /// An in-process OpenNFS application with every listener on loopback ephemeral ports, a local export <c>/data</c> holding
    /// <c>hello.txt</c> ("hello"), and an optional RPCSEC_GSS mechanism, for the RPCSEC_GSS hardening suite. Disposing stops
    /// every listener and deletes the export.
    /// </summary>
    internal sealed class HardeningGssServer : IAsyncDisposable
    {
        private HardeningGssServer(OpenNfsServerApplication application, string rootDirectory, HardeningGssTestMechanism? mechanism, bool singlePort)
        {
            Application = application;
            RootDirectory = rootDirectory;
            Mechanism = mechanism;
            SinglePort = singlePort;
        }

        internal OpenNfsServerApplication Application { get; }

        internal string RootDirectory { get; }

        internal HardeningGssTestMechanism? Mechanism { get; }

        internal bool SinglePort { get; }

        internal static async Task<HardeningGssServer> StartAsync(
            CancellationToken cancellationToken,
            bool withMechanism = true,
            RpcSecGssServerOptions? options = null,
            bool singlePort = false,
            INfsFileSystem? fileSystem = null)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningGss", Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);
            await File.WriteAllTextAsync(Path.Combine(exportRoot, "hello.txt"), "hello", cancellationToken).ConfigureAwait(false);

            HardeningGssTestMechanism? mechanism = withMechanism ? new HardeningGssTestMechanism() : null;
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("opennfs-hardening-gss")
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/data", exportRoot);
            if (fileSystem is null)
            {
                builder.UseLocalFileSystem();
            }
            else
            {
                builder.UseFileSystem(fileSystem);
            }

            if (mechanism is not null)
            {
                if (options is null)
                {
                    builder.UseRpcSecGssMechanism(mechanism);
                }
                else
                {
                    builder.UseRpcSecGssMechanism(mechanism, options);
                }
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

            return new HardeningGssServer(application, rootDirectory, mechanism, singlePort);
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
