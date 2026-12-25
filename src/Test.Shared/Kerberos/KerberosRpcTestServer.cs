namespace Test.Shared.Kerberos
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.Kerberos;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-process OpenNFS server whose MOUNT and NFSv3 (and optionally NFSv4.1) listeners run RPCSEC_GSS with
    /// <see cref="OpenNfsManagedKerberosMechanism"/>, serving <c>/data</c> and <c>/other</c> from a recording file system.
    /// </summary>
    internal sealed class KerberosRpcTestServer : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;
        private readonly string _RootDirectory;

        private KerberosRpcTestServer(OpenNfsServerApplication application, string rootDirectory, OpenNfsManagedKerberosMechanism mechanism, TransportSecurityRecordingFileSystem fileSystem)
        {
            _Application = application;
            _RootDirectory = rootDirectory;
            Mechanism = mechanism;
            FileSystem = fileSystem;
        }

        internal int MountPort => _Application.MountPort;

        internal int NfsPort => _Application.NfsPort;

        internal int Nfs40Port => _Application.Nfs40Port;

        internal int Nfs41Port => _Application.Nfs41Port;

        internal OpenNfsManagedKerberosMechanism Mechanism { get; }

        internal TransportSecurityRecordingFileSystem FileSystem { get; }

        internal static async Task<KerberosRpcTestServer> StartAsync(OpenNfsManagedKerberosMechanismOptions options, CancellationToken cancellationToken, bool enableNfs41 = false)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.KerberosAcceptor", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "data"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "other"));
            File.WriteAllText(Path.Combine(rootDirectory, "data", "hello.txt"), "hello");
            OpenNfsManagedKerberosMechanism mechanism = new OpenNfsManagedKerberosMechanism(options);
            TransportSecurityRecordingFileSystem fileSystem = new TransportSecurityRecordingFileSystem();
            OpenNfsServerApplication application = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .UseRpcSecGssMechanism(mechanism)
                .AddExport("/data", Path.Combine(rootDirectory, "data"))
                .AddExport("/other", Path.Combine(rootDirectory, "other"))
                .BuildApplication(new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = "127.0.0.1",
                    EnableNfsV3 = true,
                    EnableNfs40 = true,
                    EnableNfs41 = enableNfs41,
                    MountPort = 0,
                    NfsPort = 0,
                    NlmPort = 0,
                    NsmPort = 0,
                    Nfs40Port = 0,
                    Nfs41Port = 0,
                    Nfs42Port = 0,
                });
            KerberosRpcTestServer server = new KerberosRpcTestServer(application, rootDirectory, mechanism, fileSystem);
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
