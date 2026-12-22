namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A server whose MOUNT and NFSv3 listeners run RPCSEC_GSS (RFC 2203) with a given mechanism, optionally with RPC-with-TLS.
    /// </summary>
    internal sealed class RpcSecGssComplianceServer : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;
        private readonly string _RootDirectory;

        private RpcSecGssComplianceServer(OpenNfsServerApplication application, string rootDirectory)
        {
            _Application = application;
            _RootDirectory = rootDirectory;
        }

        internal int MountPort => _Application.MountPort;

        internal int NfsPort => _Application.NfsPort;

        internal static async Task<RpcSecGssComplianceServer> StartAsync(IRpcSecGssMechanism mechanism, CancellationToken cancellationToken, RpcTlsServerOptions? tls = null)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.ComplianceRpcSecGss", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "export"));
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(new TransportSecurityRecordingFileSystem())
                .UseRpcSecGssMechanism(mechanism)
                .AddExport("/data", Path.Combine(rootDirectory, "export"));
            if (tls is not null)
            {
                builder.UseTls(tls);
            }

            OpenNfsServerApplication application = builder.BuildApplication(new OpenNfsServerApplicationOptions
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
            RpcSecGssComplianceServer server = new RpcSecGssComplianceServer(application, rootDirectory);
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
