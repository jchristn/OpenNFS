namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Protocol.V41.Sessions;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Telemetry;

    /// <summary>
    /// TCP host for the server-owned NFSv4.1 surface (RFC 8881).
    /// </summary>
    public sealed class OpenNfsTcpNfs41ServerHost : IAsyncDisposable
    {
        /// <summary>The default lease time, in seconds, used when the host is started without explicit options.</summary>
        public const int DefaultLeaseTimeSeconds = 90;

        /// <summary>The default maximum READ and WRITE size, in bytes, used when the host is started without explicit options.</summary>
        public const int DefaultMaximumIoSize = 1024 * 1024;

        /// <summary>The default implementation domain reported in EXCHANGE_ID eir_server_impl_id.</summary>
        public const string DefaultImplementationDomain = "opennfs";

        /// <summary>The default implementation name reported in EXCHANGE_ID eir_server_impl_id.</summary>
        public const string DefaultImplementationName = "OpenNFS NFSv4.1 server";

        private static readonly TimeSpan _MinimumIdleTimeout = TimeSpan.FromMinutes(5);

        private readonly Task _AcceptLoopTask;
        private readonly Task _LeaseLoopTask;
        private readonly CancellationTokenSource _CancellationTokenSource = new CancellationTokenSource();
        private readonly List<Task> _ConnectionTasks = new List<Task>();
        private readonly TcpListener _Listener;
        private readonly Nfs41CompoundService _Service;
        private readonly object _SyncRoot = new object();
        private readonly RpcServerConnectionOptions _ConnectionOptions;
        private readonly string _ListenerName;

        private OpenNfsTcpNfs41ServerHost(
            OpenNfsServerSettings settings,
            TcpListener listener,
            Nfs41CompoundService service,
            string listenerName,
            OpenNfsListeners listenerFlag,
            bool runLeaseLoop)
        {
            _Listener = listener;
            _Service = service;
            _ListenerName = listenerName;
            Nfs41ServerOptions options = service.Services.Options;
            _ConnectionOptions = settings.CreateConnectionOptions(
                listenerName,
                listenerFlag,
                ComputeIdleTimeout(options),
                (int)Math.Min(RpcServerLimits.MaximumMaximumRecordLength, (long)Math.Max(options.MaximumReadSize, options.MaximumWriteSize) + RpcServerLimits.RecordOverheadAllowance));
            _AcceptLoopTask = AcceptLoopAsync(_CancellationTokenSource.Token);
            _LeaseLoopTask = runLeaseLoop ? RunLeaseLoopAsync(service, _CancellationTokenSource.Token) : Task.CompletedTask;
        }

        /// <summary>
        /// Gets the bound TCP port for the NFSv4.1 listener.
        /// </summary>
        public int NfsPort
        {
            get
            {
                return ((IPEndPoint)_Listener.LocalEndpoint).Port;
            }
        }

        internal Nfs41OperationServices Services => _Service.Services;

        /// <summary>
        /// Starts a TCP host over the server-owned NFSv4.1 services with default lease, grace and I/O settings.
        /// </summary>
        /// <param name="server">Configured server surface.</param>
        /// <param name="sessionProcessor">Session processor whose configuration supplies the server owner, scope and channel maximums.</param>
        /// <param name="listenerAddress">Listener address. Defaults to <c>0.0.0.0</c>.</param>
        /// <param name="nfsPort">NFSv4.1 TCP port. Use <c>0</c> for an ephemeral port.</param>
        /// <returns>The started host wrapper.</returns>
        public static OpenNfsTcpNfs41ServerHost Start(
            OpenNfsServer server,
            Nfs41SessionOperationProcessor sessionProcessor,
            string? listenerAddress = null,
            int nfsPort = 0)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(sessionProcessor);
            Nfs41ServerOptions options = CreateOptions(
                sessionProcessor.Configuration,
                TimeSpan.FromSeconds(DefaultLeaseTimeSeconds),
                TimeSpan.Zero,
                DefaultImplementationDomain,
                DefaultImplementationName,
                DefaultMaximumIoSize,
                DefaultMaximumIoSize);
            return Start(server, options, listenerAddress, nfsPort, null);
        }

        /// <summary>
        /// Creates the NFSv4.1 request handler without opening a listener, for a listener that serves NFSv4.1 together with
        /// other versions on one port. The handler takes the request, the connection identity (the client's address and port),
        /// and a cancellation token. Leases of clients that stop sending SEQUENCE expire when another SEQUENCE arrives; use the
        /// server application's single-port mode for periodic expiry.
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
            Nfs41ServerOptions options = CreateOptions(
                sessionProcessor.Configuration,
                TimeSpan.FromSeconds(DefaultLeaseTimeSeconds),
                TimeSpan.Zero,
                DefaultImplementationDomain,
                DefaultImplementationName,
                DefaultMaximumIoSize,
                DefaultMaximumIoSize);
            Nfs41CompoundService service = new Nfs41CompoundService(new Nfs41OperationServices(server, options, null));
            return CreateHandler(service);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _CancellationTokenSource.Cancel();

            try
            {
                _Listener.Stop();
            }
            catch (SocketException)
            {
            }

            try
            {
                await _AcceptLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            try
            {
                await _LeaseLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            Task[] activeConnectionTasks;
            lock (_SyncRoot)
            {
                activeConnectionTasks = _ConnectionTasks.ToArray();
            }

            try
            {
                await Task.WhenAll(activeConnectionTasks).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Connections that were still open when the host stopped end with cancellation or transport errors;
                // those per-connection outcomes must not fail the shutdown itself.
            }

            _CancellationTokenSource.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(_ListenerName);
        }

        internal static Nfs41ServerOptions CreateOptions(
            Nfs41ServerConfiguration configuration,
            TimeSpan leaseTime,
            TimeSpan gracePeriod,
            string implementationDomain,
            string implementationName,
            int maximumReadSize,
            int maximumWriteSize)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            // RFC 8881 18.36.3: the server may lower the fore channel's ca_maxrequestsize and ca_maxresponsesize. They are
            // held to the listener's record limit (the larger of maxread and maxwrite plus
            // RpcServerLimits.RecordOverheadAllowance), so a request the session admits is never cut off by the transport.
            long recordLimit = Math.Min(
                RpcServerLimits.MaximumMaximumRecordLength,
                (long)Math.Max(maximumReadSize, maximumWriteSize) + RpcServerLimits.RecordOverheadAllowance);
            Nfs41ChannelAttributes configuredFore = configuration.ForeChannelMaximums;
            Nfs41ChannelAttributes foreChannelMaximums = new Nfs41ChannelAttributes(
                configuredFore.HeaderPadSize,
                (uint)Math.Min(configuredFore.MaximumRequestSize, recordLimit),
                (uint)Math.Min(configuredFore.MaximumResponseSize, recordLimit),
                (uint)Math.Min(configuredFore.MaximumCachedResponseSize, recordLimit),
                configuredFore.MaximumOperations,
                configuredFore.MaximumRequests);
            Nfs41StateOptions stateOptions = new Nfs41StateOptions(
                leaseTime,
                gracePeriod,
                configuration.ServerOwner.GetMajorId(),
                configuration.ServerOwner.MinorId,
                configuration.ServerScope.ToArray(),
                foreChannelMaximums,
                configuration.BackChannelMaximums,
                implementationDomain,
                implementationName);
            TimeSpan sweep = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, leaseTime.Ticks / 4L));
            return new Nfs41ServerOptions(stateOptions, (uint)maximumReadSize, (uint)maximumWriteSize, sweep);
        }

        internal static OpenNfsTcpNfs41ServerHost Start(
            OpenNfsServer server,
            Nfs41ServerOptions options,
            string? listenerAddress,
            int nfsPort,
            Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(options);
            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4.1 listener port must be between 0 and 65535.");
            }

            Nfs41CompoundService service = new Nfs41CompoundService(new Nfs41OperationServices(server, options, utcNow));
            return Start(server, service, OpenNfsTelemetryNames.ListenerNfs41, OpenNfsListeners.Nfs41, listenerAddress, nfsPort, true);
        }

        /// <summary>
        /// Starts a listener over an existing dispatcher, so listeners for different minor versions (the NFSv4.1 port and the
        /// NFSv4.2 port) share one set of client IDs, sessions and state. Exactly one of the listeners sharing services should
        /// run the lease sweep.
        /// </summary>
        internal static OpenNfsTcpNfs41ServerHost Start(
            OpenNfsServer server,
            Nfs41CompoundService service,
            string listenerName,
            OpenNfsListeners listenerFlag,
            string? listenerAddress,
            int nfsPort,
            bool runLeaseLoop)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(service);
            ArgumentException.ThrowIfNullOrWhiteSpace(listenerName);
            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4 listener port must be between 0 and 65535.");
            }

            IPAddress bindAddress = ResolveBindAddress(listenerAddress);
            TcpListener listener = new TcpListener(bindAddress, nfsPort);
            listener.Start();
            OpenNfsServerInstrumentation.ListenerStarted(listenerName);
            return new OpenNfsTcpNfs41ServerHost(server.Settings, listener, service, listenerName, listenerFlag, runLeaseLoop);
        }

        internal static Nfs41RequestHandlerHost StartRequestHandler(
            OpenNfsServer server,
            Nfs41ServerOptions options,
            Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(options);
            Nfs41CompoundService service = new Nfs41CompoundService(new Nfs41OperationServices(server, options, utcNow));
            return new Nfs41RequestHandlerHost(service, CreateHandler(service));
        }

        internal static Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> CreateHandler(Nfs41CompoundService service)
        {
            ArgumentNullException.ThrowIfNull(service);
            return (request, connectionIdentity, cancellationToken) => OpenNfsServerInstrumentation.InstrumentHandler(
                (message, token) => service.DispatchAsync(message, connectionIdentity, token),
                connectionIdentity)(request, cancellationToken);
        }

        internal static async Task RunLeaseLoopAsync(Nfs41CompoundService service, CancellationToken cancellationToken)
        {
            TimeSpan interval = service.Services.Options.LeaseSweepInterval;
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                    await service.SweepLeasesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    // A host failure while releasing an expired client's locks must not stop lease expiry.
                }
            }
        }

        private static TimeSpan ComputeIdleTimeout(Nfs41ServerOptions options)
        {
            // NFSv4.1 clients keep connections open and idle between bursts (RFC 8881 2.10.11 expects the server to keep
            // them); a connection is only dropped once it has been silent for several leases.
            TimeSpan fourLeases = TimeSpan.FromTicks(options.StateOptions.LeaseTime.Ticks * 4L);
            return fourLeases > _MinimumIdleTimeout ? fourLeases : _MinimumIdleTimeout;
        }

        private static IPAddress ResolveBindAddress(string? listenerAddress)
        {
            if (string.IsNullOrWhiteSpace(listenerAddress))
            {
                return IPAddress.Any;
            }

            if (IPAddress.TryParse(listenerAddress, out IPAddress? parsedAddress))
            {
                return parsedAddress;
            }

            IPAddress[] resolvedAddresses = Dns.GetHostAddresses(listenerAddress);
            for (int index = 0; index < resolvedAddresses.Length; index++)
            {
                if (resolvedAddresses[index].AddressFamily == AddressFamily.InterNetwork)
                {
                    return resolvedAddresses[index];
                }
            }

            if (resolvedAddresses.Length > 0)
            {
                return resolvedAddresses[0];
            }

            throw new InvalidOperationException("The listener address '" + listenerAddress + "' could not be resolved to any bindable IP address.");
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient? client = null;

                try
                {
                    client = await _Listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    // A failed accept (out of descriptors, a reset before the accept completed) must not end the listener.
                    if (!await RpcAcceptLoopSupport.DelayAfterAcceptFailureAsync(cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    continue;
                }

                Task connectionTask = HandleConnectionAsync(client, cancellationToken);
                lock (_SyncRoot)
                {
                    _ConnectionTasks.Add(connectionTask);
                }

                _ = connectionTask.ContinueWith(
                    completedTask =>
                    {
                        lock (_SyncRoot)
                        {
                            _ConnectionTasks.Remove(completedTask);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        private async Task HandleConnectionAsync(TcpClient client, CancellationToken cancellationToken)
        {
            // The shared connection loop (RPC-with-TLS, RFC 9289) names each connection by the client's address and
            // port and attaches RpcConnectionInfo, with the TLS outcome, to every request.
            string? connectionIdentity = null;
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler = CreateHandler(_Service);
            try
            {
                await RpcTcpServerConnection.RunAsync(
                    client,
                    _ConnectionOptions,
                    (request, identity, token) =>
                    {
                        connectionIdentity = identity;
                        return handler(request, identity, token);
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (connectionIdentity is not null)
                {
                    _Service.ConnectionClosed(connectionIdentity);
                }
            }
        }
    }
}
