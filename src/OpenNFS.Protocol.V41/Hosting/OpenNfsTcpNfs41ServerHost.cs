namespace OpenNFS.Protocol.V41.Hosting
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Minimal TCP host for the current NFSv4.1 session-management surface.
    /// </summary>
    /// <remarks>
    /// The host accepts ONC RPC connections, reads <c>NFSPROC4_COMPOUND</c> requests, and routes them
    /// through the supplied <see cref="Nfs41SessionOperationProcessor"/> via <see cref="Nfs41CompoundService"/>.
    /// The current implementation only handles the session-management operations and surfaces
    /// <c>NFS4ERR_NOTSUPP</c> for everything else; the broader operation surface lands in subsequent
    /// Phase 10 tasks.
    /// </remarks>
    public sealed class OpenNfsTcpNfs41ServerHost : IAsyncDisposable
    {
        private readonly CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
        private readonly List<Task> connectionTasks = new List<Task>();
        private readonly TcpListener listener;
        private readonly Nfs41CompoundService service;
        private readonly Task acceptLoopTask;
        private readonly object syncRoot = new object();

        private OpenNfsTcpNfs41ServerHost(TcpListener listener, Nfs41CompoundService service)
        {
            this.listener = listener;
            this.service = service;
            acceptLoopTask = AcceptLoopAsync(cancellationTokenSource.Token);
        }

        /// <summary>
        /// Gets the bound TCP port for the NFSv4.1 listener.
        /// </summary>
        public int NfsPort => ((IPEndPoint)listener.LocalEndpoint).Port;

        /// <summary>
        /// Starts a minimal TCP host over the supplied processor.
        /// </summary>
        /// <param name="processor">The configured session-management processor.</param>
        /// <param name="listenerAddress">Listener address. Defaults to <c>0.0.0.0</c>.</param>
        /// <param name="nfsPort">NFSv4.1 TCP port. Use <c>0</c> for an ephemeral port.</param>
        /// <returns>The started host wrapper.</returns>
        public static OpenNfsTcpNfs41ServerHost Start(
            Nfs41SessionOperationProcessor processor,
            string? listenerAddress = null,
            int nfsPort = 0)
        {
            ArgumentNullException.ThrowIfNull(processor);

            if (nfsPort < 0 || nfsPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(nfsPort), nfsPort, "The NFSv4.1 listener port must be between 0 and 65535.");
            }

            IPAddress bindAddress = ResolveBindAddress(listenerAddress);
            Nfs41CompoundService service = new Nfs41CompoundService(processor);
            TcpListener listener = new TcpListener(bindAddress, nfsPort);
            listener.Start();
            OpenNfsServerInstrumentation.ListenerStarted(OpenNfsTelemetryNames.ListenerNfs41);

            return new OpenNfsTcpNfs41ServerHost(listener, service);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            cancellationTokenSource.Cancel();

            try
            {
                listener.Stop();
            }
            catch (SocketException)
            {
            }

            try
            {
                await acceptLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            Task[] activeConnectionTasks;
            lock (syncRoot)
            {
                activeConnectionTasks = connectionTasks.ToArray();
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
            cancellationTokenSource.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(OpenNfsTelemetryNames.ListenerNfs41);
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

                Task connectionTask = HandleConnectionAsync(client, cancellationToken);

                lock (syncRoot)
                {
                    connectionTasks.Add(connectionTask);
                }

                _ = connectionTask.ContinueWith(
                    completedTask =>
                    {
                        lock (syncRoot)
                        {
                            connectionTasks.Remove(completedTask);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        private async Task HandleConnectionAsync(TcpClient client, CancellationToken cancellationToken)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            {
                OpenNfsServerInstrumentation.BeginConnectionScope();
                long connectionOpenedTimestamp = OpenNfsServerInstrumentation.ConnectionOpened(OpenNfsTelemetryNames.ListenerNfs41);
                string closeReason = OpenNfsTelemetryNames.ReasonShutdown;
                try
                {
                    string remoteEndpoint = client.Client.RemoteEndPoint?.ToString() ?? Guid.NewGuid().ToString();
                    Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch = OpenNfsServerInstrumentation.InstrumentHandler(
                        (message, token) => service.DispatchAsync(message, remoteEndpoint, token),
                        remoteEndpoint);
                    RpcTcpTransport transport = new RpcTcpTransport(
                        stream,
                        new RpcTransportOptions(
                            timeouts: new RpcTransportTimeouts(
                                readTimeout: TimeSpan.FromSeconds(60),
                                writeTimeout: TimeSpan.FromSeconds(60))));

                    while (!cancellationToken.IsCancellationRequested)
                    {
                        RpcMessageEnvelope request;
                        try
                        {
                            request = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch (EndOfStreamException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonClientClosed;
                            break;
                        }
                        catch (IOException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonIoError;
                            break;
                        }
                        catch (TimeoutException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonIdleTimeout;
                            break;
                        }

                        RpcMessageEnvelope reply;
                        try
                        {
                            reply = await dispatch(request, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception)
                        {
                            if (request.Header.body?.mtype != msg_type.CALL)
                            {
                                closeReason = OpenNfsTelemetryNames.ReasonProtocolError;
                                break;
                            }

                            reply = RpcMessageFactory.CreateAcceptedReply(
                                xid: request.Header.xid,
                                status: accept_stat.SYSTEM_ERR);
                        }

                        try
                        {
                            long sendStartTimestamp = Stopwatch.GetTimestamp();
                            await transport.SendAsync(reply, cancellationToken).ConfigureAwait(false);
                            OpenNfsServerInstrumentation.RecordStage(request, OpenNfsTelemetryNames.StageSend, sendStartTimestamp);
                        }
                        catch (IOException)
                        {
                            closeReason = OpenNfsTelemetryNames.ReasonSendFailed;
                            break;
                        }
                    }
                }
                finally
                {
                    OpenNfsServerInstrumentation.ConnectionClosed(OpenNfsTelemetryNames.ListenerNfs41, closeReason, connectionOpenedTimestamp);
                }
            }
        }
    }
}
