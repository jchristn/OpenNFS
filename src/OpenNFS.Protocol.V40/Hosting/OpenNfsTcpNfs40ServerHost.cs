namespace OpenNFS.Protocol.V40.Hosting
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Minimal TCP host for the current NFSv4.0 request surface.
    /// </summary>
    public sealed class OpenNfsTcpNfs40ServerHost : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
        private readonly List<Task> _connectionTasks = new List<Task>();
        private readonly TcpListener _listener;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> _requestHandler;
        private readonly Task _acceptLoopTask;
        private readonly RpcServerConnectionOptions _connectionOptions;
        private readonly object _syncRoot = new object();

        private OpenNfsTcpNfs40ServerHost(
            OpenNfsServerSettings settings,
            TcpListener listener,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> requestHandler)
        {
            _listener = listener;
            _requestHandler = requestHandler;
            _connectionOptions = settings.CreateConnectionOptions(OpenNfsTelemetryNames.ListenerNfs40, OpenNfsListeners.Nfs40, TimeSpan.Zero, 0);
            _acceptLoopTask = AcceptLoopAsync(_listener, _requestHandler, _cancellationTokenSource.Token);
        }

        /// <summary>
        /// Gets the bound TCP port for the NFSv4.0 listener.
        /// </summary>
        public int NfsPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>
        /// Starts the minimal TCP host over the current NFSv4.0 request surface.
        /// </summary>
        /// <param name="server">Configured OpenNFS server surface.</param>
        /// <param name="listenerAddress">Listener address. Defaults to the configured server listener address.</param>
        /// <param name="nfsPort">NFSv4.0 TCP port. Use <c>0</c> for an ephemeral port.</param>
        /// <returns>The started host wrapper.</returns>
        public static OpenNfsTcpNfs40ServerHost Start(
            OpenNfsServer server,
            string? listenerAddress = null,
            int nfsPort = 2049)
        {
            ArgumentNullException.ThrowIfNull(server);

            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4.0 listener port must be between 0 and 65535.");
            }

            return StartCore(server, listenerAddress, nfsPort, new Nfs40CompoundService(server));
        }

        /// <summary>
        /// Starts an NFSv4.0 listener whose clients get <paramref name="leaseWindow"/> as their lease, for tests whose
        /// clients wait for leases to end.
        /// </summary>
        internal static OpenNfsTcpNfs40ServerHost Start(OpenNfsServer server, string? listenerAddress, int nfsPort, TimeSpan leaseWindow)
        {
            ArgumentNullException.ThrowIfNull(server);
            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4.0 listener port must be between 0 and 65535.");
            }

            return StartCore(server, listenerAddress, nfsPort, new Nfs40CompoundService(server, leaseWindow, null, null));
        }

        private static OpenNfsTcpNfs40ServerHost StartCore(OpenNfsServer server, string? listenerAddress, int nfsPort, Nfs40CompoundService service)
        {
            IPAddress bindAddress = ResolveBindAddress(listenerAddress ?? server.Settings.ListenerAddress);
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> requestHandler = OpenNfsServerInstrumentation.InstrumentHandler(service.DispatchAsync);
            TcpListener listener = new TcpListener(bindAddress, nfsPort);
            listener.Start();

            OpenNfsServerInstrumentation.ListenerStarted(OpenNfsTelemetryNames.ListenerNfs40);
            return new OpenNfsTcpNfs40ServerHost(server.Settings, listener, requestHandler);
        }

        /// <summary>
        /// Creates the instrumented NFSv4.0 request handler without opening a listener, for a listener that serves NFSv4.0
        /// together with other versions on one port.
        /// </summary>
        /// <param name="server">Configured OpenNFS server surface.</param>
        /// <returns>The request handler.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="server"/> is null.</exception>
        public static Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> CreateRequestHandler(OpenNfsServer server)
        {
            ArgumentNullException.ThrowIfNull(server);
            Nfs40CompoundService service = new Nfs40CompoundService(server);
            return OpenNfsServerInstrumentation.InstrumentHandler(service.DispatchAsync);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _cancellationTokenSource.Cancel();

            try
            {
                _listener.Stop();
            }
            catch (SocketException)
            {
            }

            try
            {
                await _acceptLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            Task[] connectionTasks;
            lock (_syncRoot)
            {
                connectionTasks = _connectionTasks.ToArray();
            }

            try
            {
                await Task.WhenAll(connectionTasks).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Connections that were still open when the host stopped end with cancellation or transport errors;
                // those per-connection outcomes must not fail the shutdown itself.
            }
            _cancellationTokenSource.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(OpenNfsTelemetryNames.ListenerNfs40);
        }

        private static IPAddress ResolveBindAddress(string listenerAddress)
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

        private async Task AcceptLoopAsync(
            TcpListener listener,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> requestHandler,
            CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient? client = null;

                try
                {
                    client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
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

                Task connectionTask = RpcTcpServerConnection.RunAsync(
                    client,
                    _connectionOptions,
                    (request, connectionIdentity, token) => requestHandler(request, token),
                    cancellationToken);

                lock (_syncRoot)
                {
                    _connectionTasks.Add(connectionTask);
                }

                _ = connectionTask.ContinueWith(
                    completedTask =>
                    {
                        lock (_syncRoot)
                        {
                            _connectionTasks.Remove(completedTask);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }
}
