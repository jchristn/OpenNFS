namespace OpenNFS.Server.Internal.RpcBind
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server.Internal.Datagrams;
    using OpenNFS.Telemetry;

    /// <summary>
    /// rpcbind (RFC 1833: portmap version 2, rpcbind versions 3 and 4) on TCP and UDP for the programs one server application
    /// serves. The registrations are fixed when the application starts: SET and UNSET are refused, whoever calls.
    /// </summary>
    internal sealed class RpcBindServerHost : IAsyncDisposable
    {
        private const uint RpcBindProgram = 100000;
        private const uint TcpProtocol = 6;
        private const uint UdpProtocol = 17;
        private const int MaximumAddressServices = 64;
        private readonly CancellationTokenSource _Stopping = new CancellationTokenSource();
        private readonly ConcurrentDictionary<string, RpcBindService> _Services = new ConcurrentDictionary<string, RpcBindService>(StringComparer.Ordinal);
        private readonly List<mapping> _Mappings;
        private readonly RpcServerConnectionOptions _ConnectionOptions;
        private readonly TcpListener _Listener;
        private readonly RpcUdpServerHost _Datagrams;
        private readonly object _SyncRoot = new object();
        private readonly HashSet<Task> _Connections = new HashSet<Task>();
        private readonly Task _AcceptLoop;

        private RpcBindServerHost(RpcServerConnectionOptions connectionOptions, TcpListener listener, RpcUdpServerHost datagrams, List<mapping> mappings, Func<RpcMessageEnvelope, RpcMessageEnvelope>?[] dispatch)
        {
            _ConnectionOptions = connectionOptions;
            _Listener = listener;
            _Datagrams = datagrams;
            _Mappings = mappings;
            dispatch[0] = Dispatch;
            OpenNfsServerInstrumentation.ListenerStarted(OpenNfsTelemetryNames.ListenerRpcBind);
            _AcceptLoop = AcceptLoopAsync();
        }

        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        /// <summary>
        /// Opens the port on TCP and UDP.
        /// </summary>
        /// <param name="settings">The server's settings.</param>
        /// <param name="listenerAddress">The address to listen on.</param>
        /// <param name="port">The port, normally 111.</param>
        /// <param name="programs">The programs served, each with its version, port, and whether UDP serves it too.</param>
        /// <returns>The started host.</returns>
        internal static RpcBindServerHost Start(
            OpenNfsServerSettings settings,
            string listenerAddress,
            int port,
            IReadOnlyList<(uint Program, uint Version, int Port, bool Udp)> programs)
        {
            TcpListener listener = new TcpListener(RpcUdpServerHost.ResolveBindAddress(listenerAddress), port);
            listener.Start();
            RpcUdpServerHost? datagrams = null;
            try
            {
                int boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                List<mapping> mappings = new List<mapping>();
                for (uint version = 2; version <= 4; version++)
                {
                    Add(mappings, RpcBindProgram, version, boundPort, udp: true);
                }

                for (int index = 0; index < programs.Count; index++)
                {
                    Add(mappings, programs[index].Program, programs[index].Version, programs[index].Port, programs[index].Udp);
                }

                // The datagram host needs its handler before this host exists.
                Func<RpcMessageEnvelope, RpcMessageEnvelope>?[] dispatch = new Func<RpcMessageEnvelope, RpcMessageEnvelope>?[1];
                datagrams = RpcUdpServerHost.Start(
                    listenerAddress,
                    boundPort,
                    OpenNfsTelemetryNames.ListenerRpcBind,
                    (request, token) => dispatch[0] is Func<RpcMessageEnvelope, RpcMessageEnvelope> ready
                        ? Task.FromResult(ready(request))
                        : throw new OperationCanceledException("The listener is still starting."));
                RpcServerConnectionOptions connectionOptions = RpcServerConnectionOptions.Create(
                    OpenNfsTelemetryNames.ListenerRpcBind,
                    tls: null,
                    requireTls: false,
                    settings.TransportLimits,
                    settings.ConnectionGate,
                    TimeSpan.Zero,
                    0,
                    proxyProtocol: settings.ProxyProtocol);
                return new RpcBindServerHost(connectionOptions, listener, datagrams, mappings, dispatch);
            }
            catch (Exception)
            {
                listener.Stop();
                throw;
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await _Stopping.CancelAsync().ConfigureAwait(false);
            _Listener.Stop();
            await _Datagrams.DisposeAsync().ConfigureAwait(false);
            await _AcceptLoop.ConfigureAwait(false);
            Task[] connections;
            lock (_SyncRoot)
            {
                connections = new Task[_Connections.Count];
                _Connections.CopyTo(connections);
            }

            try
            {
                await Task.WhenAll(connections).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Connections still open end with cancellation or transport errors, which must not fail the shutdown.
            }

            _Stopping.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(OpenNfsTelemetryNames.ListenerRpcBind);
        }

        private static void Add(List<mapping> mappings, uint program, uint version, int port, bool udp)
        {
            mappings.Add(new mapping { prog = program, vers = version, prot = TcpProtocol, port = (uint)port });
            if (udp)
            {
                mappings.Add(new mapping { prog = program, vers = version, prot = UdpProtocol, port = (uint)port });
            }
        }

        private RpcMessageEnvelope Dispatch(RpcMessageEnvelope request)
        {
            call_body? call = request.Header.body?.cbody;
            if (call is not null && call.prog == RpcBindProgram && (call.proc == 1U || call.proc == 2U) && call.vers >= 2U && call.vers <= 4U)
            {
                // PMAPPROC_SET, PMAPPROC_UNSET, RPCBPROC_SET and RPCBPROC_UNSET answer FALSE: nothing but this application may
                // send a client of the server to another port.
                return RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.SUCCESS, procedurePayload: new byte[4]);
            }

            return ServiceFor(request.Connection?.LocalEndPoint?.Address ?? IPAddress.Loopback).Dispatch(request);
        }

        /// <summary>
        /// The registrations with the address the client reached this listener at. Versions 3 and 4 answer whole addresses
        /// (RFC 1833 Section 2.2.1), and the client must be able to use them.
        /// </summary>
        private RpcBindService ServiceFor(IPAddress localAddress)
        {
            string host = OpenNFS.Server.State.NfsStateMonitoredClient.Format(localAddress);
            if (_Services.TryGetValue(host, out RpcBindService? existing))
            {
                return existing;
            }

            RpcBindService service = new RpcBindService(host);
            for (int index = 0; index < _Mappings.Count; index++)
            {
                service.Register(_Mappings[index]);
            }

            if (_Services.Count >= MaximumAddressServices)
            {
                _Services.Clear();
            }

            return _Services.GetOrAdd(host, service);
        }

        private async Task AcceptLoopAsync()
        {
            while (!_Stopping.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _Listener.AcceptTcpClientAsync(_Stopping.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException || exception is ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    if (!await RpcAcceptLoopSupport.DelayAfterAcceptFailureAsync(_Stopping.Token).ConfigureAwait(false))
                    {
                        return;
                    }

                    continue;
                }

                Task connection = RpcTcpServerConnection.RunAsync(
                    client,
                    _ConnectionOptions,
                    (request, identity, token) => Task.FromResult(Dispatch(request)),
                    _Stopping.Token);
                lock (_SyncRoot)
                {
                    _Connections.Add(connection);
                }

                _ = connection.ContinueWith(
                    completed =>
                    {
                        lock (_SyncRoot)
                        {
                            _Connections.Remove(completed);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }
}
