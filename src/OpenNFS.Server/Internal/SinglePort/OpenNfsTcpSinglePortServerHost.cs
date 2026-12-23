namespace OpenNFS.Server.Internal.SinglePort
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Telemetry;

    /// <summary>
    /// TCP host for the single NFS listener: NFSv3 and every enabled NFSv4 minor version on one port.
    /// </summary>
    internal sealed class OpenNfsTcpSinglePortServerHost : IAsyncDisposable
    {
        private readonly Task _acceptLoopTask;
        private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
        private readonly RpcServerConnectionOptions _connectionOptions;
        private readonly List<Task> _connectionTasks = new List<Task>();
        private readonly TcpListener _listener;
        private readonly NfsProgramVersionRouter _router;
        private readonly object _syncRoot = new object();

        private OpenNfsTcpSinglePortServerHost(
            OpenNfsServerSettings settings,
            TcpListener listener,
            NfsProgramVersionRouter router)
        {
            _listener = listener;
            _router = router;
            _connectionOptions = settings.CreateConnectionOptions(
                OpenNfsTelemetryNames.ListenerNfs,
                OpenNfsListeners.SingleNfsPort,
                settings.SessionListenerMinimumIdleTimeout,
                settings.SessionListenerMinimumRecordLength);
            _acceptLoopTask = AcceptLoopAsync(_cancellationTokenSource.Token);
        }

        internal int NfsPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        internal static OpenNfsTcpSinglePortServerHost Start(
            OpenNfsServer server,
            NfsProgramVersionRouter router,
            string listenerAddress,
            int port)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(router);
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "The single NFS listener port must be between 0 and 65535.");
            }

            TcpListener listener = new TcpListener(ResolveBindAddress(listenerAddress), port);
            listener.Start();
            OpenNfsServerInstrumentation.ListenerStarted(OpenNfsTelemetryNames.ListenerNfs);
            return new OpenNfsTcpSinglePortServerHost(server.Settings, listener, router);
        }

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

            Task[] activeConnectionTasks;
            lock (_syncRoot)
            {
                activeConnectionTasks = _connectionTasks.ToArray();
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

            _cancellationTokenSource.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(OpenNfsTelemetryNames.ListenerNfs);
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
                TcpClient client;

                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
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

                Task connectionTask = RpcTcpServerConnection.RunAsync(client, _connectionOptions, _router.DispatchAsync, cancellationToken);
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
