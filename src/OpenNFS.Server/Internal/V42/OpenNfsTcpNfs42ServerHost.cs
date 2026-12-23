namespace OpenNFS.Server.Internal.V42
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Telemetry;
    using Nfs41CompoundService = OpenNFS.Server.Internal.V41.Nfs41CompoundService;

    /// <summary>
    /// TCP host for NFSv4.2 (RFC 7862). NFSv4.2 is NFSv4.1 plus OPTIONAL operations (RFC 7862 Sections 1.2 and 13), so this
    /// listener serves minor version 2 COMPOUNDs with the full NFSv4.1 server: sessions, every operation REQUIRED in NFSv4.1
    /// (OPEN, CLOSE, READ, WRITE, GETATTR, SETATTR, READDIR, LOCK and the rest), the session reply limits, and the operations
    /// NFSv4.2 adds (ALLOCATE, DEALLOCATE, READ_PLUS, SEEK, COPY, CLONE, IO_ADVISE; COPY_NOTIFY, OFFLOAD_CANCEL, OFFLOAD_STATUS,
    /// WRITE_SAME, LAYOUTERROR and LAYOUTSTATS answer NFS4ERR_NOTSUPP). A COMPOUND of another minor version gets
    /// NFS4ERR_MINOR_VERS_MISMATCH. Disposal stops the listener, open connections and the lease sweep.
    /// </summary>
    public sealed class OpenNfsTcpNfs42ServerHost : IAsyncDisposable
    {
        private readonly OpenNfsTcpNfs41ServerHost _Host;

        private OpenNfsTcpNfs42ServerHost(OpenNfsTcpNfs41ServerHost host)
        {
            _Host = host;
        }

        /// <summary>
        /// Gets the bound TCP port for the NFSv4.2 listener.
        /// </summary>
        public int NfsPort
        {
            get
            {
                return _Host.NfsPort;
            }
        }

        /// <summary>
        /// Starts a TCP host that serves NFSv4.2 with the server-owned NFSv4.1 state, with default lease (90 seconds), grace
        /// (none) and maximum I/O size (1 MiB) settings. The host owns its client IDs, sessions and state; the server application
        /// (<see cref="OpenNfsServerApplication"/>) shares them with its NFSv4.1 listener instead.
        /// </summary>
        /// <param name="server">Configured server surface.</param>
        /// <param name="sessionProcessor">Session processor whose configuration supplies the server owner, scope and channel maximums.</param>
        /// <param name="listenerAddress">Listener address. Defaults to <c>0.0.0.0</c>.</param>
        /// <param name="nfsPort">NFSv4.2 TCP port, 0 to 65535. Use <c>0</c> for an ephemeral port.</param>
        /// <returns>The started host wrapper.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="server"/> or <paramref name="sessionProcessor"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="nfsPort"/> is outside 0 to 65535.</exception>
        public static OpenNfsTcpNfs42ServerHost Start(
            OpenNfsServer server,
            Nfs41SessionOperationProcessor sessionProcessor,
            string? listenerAddress = null,
            int nfsPort = 0)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(sessionProcessor);

            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4.2 listener port must be between 0 and 65535.");
            }

            Nfs41CompoundService service = CreateService(server, sessionProcessor);
            OpenNfsTcpNfs41ServerHost host = OpenNfsTcpNfs41ServerHost.Start(
                server,
                service,
                OpenNfsTelemetryNames.ListenerNfs42,
                OpenNfsListeners.Nfs42,
                listenerAddress,
                nfsPort,
                runLeaseLoop: true);
            return new OpenNfsTcpNfs42ServerHost(host);
        }

        /// <summary>
        /// Creates the NFSv4.2 request handler without opening a listener, for a listener that serves NFSv4.2 together with
        /// other versions on one port. The handler takes the request, the connection identity (the client's address and port),
        /// and a cancellation token, and serves minor version 2 COMPOUNDs with the full NFSv4.1 operation set plus the NFSv4.2
        /// operations, under default lease, grace and I/O settings. Leases of clients that stop sending SEQUENCE expire when
        /// another SEQUENCE arrives; use the server application's single-port mode for periodic expiry.
        /// </summary>
        /// <param name="server">Configured server surface.</param>
        /// <param name="sessionProcessor">Session processor whose configuration supplies the server owner, scope and channel maximums.</param>
        /// <returns>The request handler.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public static Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> CreateRequestHandler(
            OpenNfsServer server,
            Nfs41SessionOperationProcessor sessionProcessor)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(sessionProcessor);
            return OpenNfsTcpNfs41ServerHost.CreateHandler(CreateService(server, sessionProcessor));
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return _Host.DisposeAsync();
        }

        private static Nfs41CompoundService CreateService(OpenNfsServer server, Nfs41SessionOperationProcessor sessionProcessor)
        {
            Nfs41ServerOptions options = OpenNfsTcpNfs41ServerHost.CreateOptions(
                sessionProcessor.Configuration,
                TimeSpan.FromSeconds(OpenNfsTcpNfs41ServerHost.DefaultLeaseTimeSeconds),
                TimeSpan.Zero,
                OpenNfsTcpNfs41ServerHost.DefaultImplementationDomain,
                OpenNfsTcpNfs41ServerHost.DefaultImplementationName,
                OpenNfsTcpNfs41ServerHost.DefaultMaximumIoSize,
                OpenNfsTcpNfs41ServerHost.DefaultMaximumIoSize);
            Nfs41OperationServices services = new Nfs41OperationServices(server, options, null);
            return new Nfs41CompoundService(services, new Nfs42MinorVersionExtension(services), servesMinorVersion1: false);
        }
    }
}
