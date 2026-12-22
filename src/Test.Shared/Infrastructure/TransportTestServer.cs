namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;

    /// <summary>
    /// Builds and starts an <see cref="OpenNfsServerApplication"/> over a temporary local export <c>/data</c> holding
    /// <c>hello.txt</c>, with the transport options the single-port, TLS, and identity suites vary.
    /// </summary>
    internal sealed class TransportTestServer : IAsyncDisposable
    {
        internal const string HelloContents = "hello-from-opennfs-transport";

        private TransportTestServer(OpenNfsServerApplication application, TransportSecurityRecordingFileSystem fileSystem, string rootDirectory)
        {
            Application = application;
            FileSystem = fileSystem;
            RootDirectory = rootDirectory;
        }

        internal OpenNfsServerApplication Application { get; }

        internal TransportSecurityRecordingFileSystem FileSystem { get; }

        internal string RootDirectory { get; }

        internal ConcurrentQueue<RpcTlsAuditRecord> AuditRecords { get; } = new ConcurrentQueue<RpcTlsAuditRecord>();

        internal static async Task<TransportTestServer> StartAsync(
            CancellationToken cancellationToken,
            bool singlePort = false,
            int singlePortNumber = 0,
            bool enableV3 = true,
            bool enable40 = true,
            bool enable41 = false,
            bool enable42 = false,
            RpcTlsServerOptions? tls = null,
            OpenNfsListeners requireTlsOn = OpenNfsListeners.None,
            OpenNfsServerIdentity? identity = null,
            INfsWriteVerifierProvider? writeVerifier = null,
            string listenerAddress = "127.0.0.1",
            int mountPort = 0)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Transport", Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);
            await File.WriteAllTextAsync(Path.Combine(exportRoot, "hello.txt"), HelloContents, cancellationToken).ConfigureAwait(false);

            TransportSecurityRecordingFileSystem fileSystem = new TransportSecurityRecordingFileSystem();
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .UseFileHandleProvider(new OpenNFS.Server.FileHandles.PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/data", exportRoot);

            TransportTestServer? server = null;
            if (tls is not null)
            {
                builder.UseTls(tls, requireTlsOn);
            }

            if (identity is not null)
            {
                builder.WithServerIdentity(identity);
            }

            if (writeVerifier is not null)
            {
                builder.UseWriteVerifierProvider(writeVerifier);
            }

            OpenNfsServerApplication application = builder.BuildApplication(
                new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = listenerAddress,
                    EnableNfsV3 = enableV3,
                    EnableNfs40 = enable40,
                    EnableNfs41 = enable41,
                    EnableNfs42 = enable42,
                    UseSingleNfsPort = singlePort,
                    SingleNfsPort = singlePortNumber,
                    MountPort = mountPort,
                    NfsPort = 0,
                    Nfs40Port = 0,
                    Nfs41Port = 0,
                    Nfs42Port = 0,
                    NlmPort = 0,
                    NsmPort = 0,
                });

            server = new TransportTestServer(application, fileSystem, rootDirectory);
            if (tls is not null)
            {
                Action<RpcTlsAuditRecord>? previous = tls.AuditCallback;
                tls.AuditCallback = record =>
                {
                    server.AuditRecords.Enqueue(record);
                    previous?.Invoke(record);
                };
            }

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
            await Application.DisposeAsync().ConfigureAwait(false);
            try
            {
                if (Directory.Exists(RootDirectory))
                {
                    Directory.Delete(RootDirectory, recursive: true);
                }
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
