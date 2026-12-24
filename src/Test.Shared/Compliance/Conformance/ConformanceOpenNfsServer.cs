namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An OpenNFS server for one conformance run: a <see cref="OpenNFS.Server.FileSystems.LocalNfsFileSystem"/> over a
    /// fresh temporary directory, exported as <c>/export</c>, with only the listener of the protocol version under test
    /// (plus MOUNT for NFSv3) on ports from <see cref="ConformancePorts"/>. Containers reach it as
    /// <c>host.docker.internal</c>. Dispose to stop it and delete the directory.
    /// </summary>
    internal sealed class ConformanceOpenNfsServer : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;
        private readonly string _RootDirectory;

        private ConformanceOpenNfsServer(OpenNfsServerApplication application, string rootDirectory, ComplianceProtocol protocol)
        {
            _Application = application;
            _RootDirectory = rootDirectory;
            Protocol = protocol;
        }

        /// <summary>Gets the protocol version served.</summary>
        internal ComplianceProtocol Protocol { get; }

        /// <summary>Gets the NFS port of the served version.</summary>
        internal int NfsPort
        {
            get
            {
                switch (Protocol)
                {
                    case ComplianceProtocol.NfsV3: return _Application.NfsPort;
                    case ComplianceProtocol.NfsV40: return _Application.Nfs40Port;
                    case ComplianceProtocol.NfsV41: return _Application.Nfs41Port;
                    default: return _Application.Nfs42Port;
                }
            }
        }

        /// <summary>Gets the MOUNT port (NFSv3 only; 0 otherwise).</summary>
        internal int MountPort => Protocol == ComplianceProtocol.NfsV3 ? _Application.MountPort : 0;

        /// <summary>Gets the path a client mounts: <c>/export</c> for NFSv3, the root of the pseudo file system for NFSv4.</summary>
        internal string RemotePath => Protocol == ComplianceProtocol.NfsV3 ? "/export" : "/";

        /// <summary>
        /// Starts a server for one protocol version.
        /// </summary>
        /// <param name="protocol"><see cref="ComplianceProtocol.NfsV3"/>, <see cref="ComplianceProtocol.NfsV40"/>,
        /// <see cref="ComplianceProtocol.NfsV41"/> or <see cref="ComplianceProtocol.NfsV42"/>.</param>
        /// <param name="scenario">Short name used in the temporary directory name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The running server.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The protocol is not an NFS version.</exception>
        internal static Task<ConformanceOpenNfsServer> StartAsync(ComplianceProtocol protocol, string scenario, CancellationToken cancellationToken)
        {
            return StartAsync(protocol, scenario, null, cancellationToken);
        }

        /// <summary>
        /// Starts the server with <paramref name="delegations"/> as its delegation settings when not null.
        /// </summary>
        internal static async Task<ConformanceOpenNfsServer> StartAsync(ComplianceProtocol protocol, string scenario, NfsDelegationSettings? delegations, CancellationToken cancellationToken)
        {
            if (protocol != ComplianceProtocol.NfsV3 && protocol != ComplianceProtocol.NfsV40
                && protocol != ComplianceProtocol.NfsV41 && protocol != ComplianceProtocol.NfsV42)
            {
                throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Conformance servers serve NFSv3, NFSv4.0, NFSv4.1 or NFSv4.2.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Conformance", scenario + "." + Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);

            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                ListenerAddress = DockerHostListener.Address,
                EnableNfsV3 = protocol == ComplianceProtocol.NfsV3,
                EnableNfs40 = protocol == ComplianceProtocol.NfsV40,
                EnableNfs41 = protocol == ComplianceProtocol.NfsV41,
                EnableNfs42 = protocol == ComplianceProtocol.NfsV42,
                MountPort = protocol == ComplianceProtocol.NfsV3 ? ConformancePorts.Allocate() : 0,
                NfsPort = protocol == ComplianceProtocol.NfsV3 ? ConformancePorts.Allocate() : 0,
                Nfs40Port = protocol == ComplianceProtocol.NfsV40 ? ConformancePorts.Allocate() : 0,
                Nfs41Port = protocol == ComplianceProtocol.NfsV41 ? ConformancePorts.Allocate() : 0,
                Nfs42Port = protocol == ComplianceProtocol.NfsV42 ? ConformancePorts.Allocate() : 0,
            };

            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("onfs-comp-conf")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/export", exportRoot);
            if (delegations is not null)
            {
                builder.UseDelegationSettings(delegations);
            }

            OpenNfsServerApplication application = builder.BuildApplication(options);
            ConformanceOpenNfsServer server = new ConformanceOpenNfsServer(application, rootDirectory, protocol);
            try
            {
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
                return server;
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Gets the Linux kernel mount options for this server's version and ports.
        /// </summary>
        /// <returns>The <c>mount -o</c> value.</returns>
        internal string GetMountOptions()
        {
            return ConformanceMountOptions.Build(Protocol, NfsPort, MountPort);
        }

        /// <inheritdoc />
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
