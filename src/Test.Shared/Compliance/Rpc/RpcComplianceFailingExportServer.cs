namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A server whose MOUNT listener asks a throwing export provider, for the SYSTEM_ERR case.
    /// </summary>
    internal sealed class RpcComplianceFailingExportServer : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;
        private readonly string _RootDirectory;

        private RpcComplianceFailingExportServer(OpenNfsServerApplication application, string rootDirectory)
        {
            _Application = application;
            _RootDirectory = rootDirectory;
        }

        internal int MountPort => _Application.MountPort;

        internal static async Task<RpcComplianceFailingExportServer> StartAsync(CancellationToken cancellationToken)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.ComplianceRpc", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "export"));
            OpenNfsServerApplication application = new OpenNfsServerBuilder()
                .UseFileSystem(new TransportSecurityRecordingFileSystem())
                .UseExportProvider(new RpcComplianceThrowingExportProvider())
                .AddExport("/data", Path.Combine(rootDirectory, "export"))
                .BuildApplication(new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = "127.0.0.1",
                    EnableNfsV3 = true,
                    EnableNfs40 = false,
                    MountPort = 0,
                    NfsPort = 0,
                    NlmPort = 0,
                    NsmPort = 0,
                    Nfs40Port = 0,
                    Nfs41Port = 0,
                    Nfs42Port = 0,
                });
            RpcComplianceFailingExportServer server = new RpcComplianceFailingExportServer(application, rootDirectory);
            try
            {
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return server;
        }

        public async ValueTask DisposeAsync()
        {
            await _Application.DisposeAsync().ConfigureAwait(false);
            try
            {
                Directory.Delete(_RootDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
