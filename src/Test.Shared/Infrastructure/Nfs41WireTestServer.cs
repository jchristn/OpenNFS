namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Protocol.V41.Sessions;
    using OpenNFS.Protocol.V41.State;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Server.State;

    /// <summary>
    /// In-process server-owned NFSv4.1 host (RFC 8881) over a temporary directory served by LocalNfsFileSystem,
    /// with a controllable clock so lease and grace behavior can be tested without waiting.
    /// </summary>
    internal sealed class Nfs41WireTestServer : IAsyncDisposable
    {
        private readonly OpenNfsTcpNfs41ServerHost _Host;

        private Nfs41WireTestServer(OpenNfsTcpNfs41ServerHost host, string rootDirectory, string exportDirectory, MutableClock clock)
        {
            _Host = host;
            RootDirectory = rootDirectory;
            ExportDirectory = exportDirectory;
            Clock = clock;
        }

        internal string RootDirectory { get; }

        internal string ExportDirectory { get; }

        internal MutableClock Clock { get; }

        internal int Port => _Host.NfsPort;

        internal Nfs41OperationServices Services => _Host.Services;

        // Instances of one cluster share the filehandle secret, so each resolves the handles the others issue.
        private static readonly byte[] _ClusterFileHandleSecret = System.Text.Encoding.ASCII.GetBytes("nfs41-wire-cluster-handle-secret");

        internal static Nfs41WireTestServer Start()
        {
            return Start(TimeSpan.FromSeconds(90), TimeSpan.Zero, readOnly: false);
        }

        internal static Nfs41WireTestServer Start(TimeSpan leaseTime, TimeSpan gracePeriod, bool readOnly)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Nfs41Wire", Guid.NewGuid().ToString("N"));
            string exportDirectory = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportDirectory);

            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("opennfs-nfs41-wire")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/export", exportDirectory, readOnly)
                .Build();
            return StartCore(server, leaseTime, gracePeriod, rootDirectory, exportDirectory);
        }

        /// <summary>
        /// Starts the host over a caller-supplied file system exported at "/" from the given source identifier.
        /// </summary>
        internal static Nfs41WireTestServer Start(INfsFileSystem fileSystem, string exportSourceIdentifier)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("opennfs-nfs41-wire")
                .UseFileSystem(fileSystem)
                .AddExport("/", exportSourceIdentifier)
                .Build();
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Nfs41Wire", Guid.NewGuid().ToString("N"));
            return StartCore(server, TimeSpan.FromSeconds(90), TimeSpan.Zero, rootDirectory, rootDirectory);
        }

        /// <summary>
        /// Starts the host over a caller-supplied file system exported at "/" with explicit state settings, as one instance
        /// of a cluster that shares a state store (docs/clustering.md).
        /// </summary>
        internal static Nfs41WireTestServer Start(INfsFileSystem fileSystem, string exportSourceIdentifier, NfsStateSettings stateSettings, TimeSpan leaseTime)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            ArgumentNullException.ThrowIfNull(stateSettings);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("opennfs-nfs41-wire")
                .UseFileSystem(fileSystem)
                .AddExport("/", exportSourceIdentifier)
                .UseStateSettings(stateSettings)
                .UseFileHandleSecret(_ClusterFileHandleSecret)
                .Build();
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Nfs41Wire", Guid.NewGuid().ToString("N"));
            return StartCore(server, leaseTime, TimeSpan.Zero, rootDirectory, rootDirectory);
        }

        /// <summary>
        /// Starts the host over a caller-built server; the caller owns and removes its directories.
        /// </summary>
        internal static Nfs41WireTestServer Start(OpenNfsServer server)
        {
            ArgumentNullException.ThrowIfNull(server);
            string unusedRoot = Path.Combine(Path.GetTempPath(), "OpenNFS.Nfs41Wire", Guid.NewGuid().ToString("N"));
            return StartCore(server, TimeSpan.FromSeconds(90), TimeSpan.Zero, unusedRoot, unusedRoot);
        }

        /// <summary>
        /// Starts the host over a caller-built server with an explicit lease period; the caller owns its directories.
        /// </summary>
        internal static Nfs41WireTestServer Start(OpenNfsServer server, TimeSpan leaseTime)
        {
            ArgumentNullException.ThrowIfNull(server);
            string unusedRoot = Path.Combine(Path.GetTempPath(), "OpenNFS.Nfs41Wire", Guid.NewGuid().ToString("N"));
            return StartCore(server, leaseTime, TimeSpan.Zero, unusedRoot, unusedRoot);
        }

        private static Nfs41WireTestServer StartCore(OpenNfsServer server, TimeSpan leaseTime, TimeSpan gracePeriod, string rootDirectory, string exportDirectory)
        {
            byte[] identity = Encoding.UTF8.GetBytes("opennfs-nfs41-wire");
            Nfs41ChannelAttributes maximums = new Nfs41ChannelAttributes(
                headerPadSize: 0,
                maximumRequestSize: 1024 * 1024,
                maximumResponseSize: 1024 * 1024,
                maximumCachedResponseSize: 64 * 1024,
                maximumOperations: 16,
                maximumRequests: 8);
            Nfs41ServerConfiguration configuration = new Nfs41ServerConfiguration(
                new Nfs41ServerOwner(minorId: 1, majorId: identity),
                serverScope: identity,
                foreChannelMaximums: maximums,
                backChannelMaximums: maximums);

            Nfs41ServerOptions options = OpenNfsTcpNfs41ServerHost.CreateOptions(
                configuration,
                leaseTime,
                gracePeriod,
                "opennfs.test",
                "OpenNFS wire test",
                64 * 1024,
                64 * 1024);
            MutableClock clock = new MutableClock(DateTimeOffset.UtcNow);
            OpenNfsTcpNfs41ServerHost host = OpenNfsTcpNfs41ServerHost.Start(server, options, "127.0.0.1", 0, clock.UtcNow);
            return new Nfs41WireTestServer(host, rootDirectory, exportDirectory, clock);
        }

        internal string ExportPath(string relativePath)
        {
            return Path.Combine(ExportDirectory, relativePath);
        }

        public async ValueTask DisposeAsync()
        {
            await _Host.DisposeAsync().ConfigureAwait(false);
            if (!Directory.Exists(RootDirectory))
            {
                return;
            }

            try
            {
                Directory.Delete(RootDirectory, recursive: true);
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
