namespace OpenNFS.Server.Internal.Datagrams
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Serves the small RPC programs clients call over UDP: NSM, because Linux <c>sm-notify</c> uses nothing else, and
    /// rpcbind. Each datagram is one call and gets one datagram back (RFC 5531 Section 10).
    /// </summary>
    internal sealed class RpcUdpServerHost : IAsyncDisposable
    {
        private const int MaximumCallLength = 8192;
        private const int MaximumConcurrentCalls = 64;
        private readonly CancellationTokenSource _Stopping = new CancellationTokenSource();
        private readonly SemaphoreSlim _Slots = new SemaphoreSlim(MaximumConcurrentCalls, MaximumConcurrentCalls);
        private readonly Socket _Socket;
        private readonly IPEndPoint _LocalEndPoint;
        private readonly string _ListenerName;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> _Handler;
        private readonly Task _ReceiveLoop;

        private RpcUdpServerHost(Socket socket, string listenerName, Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> handler)
        {
            _Socket = socket;
            _LocalEndPoint = (IPEndPoint)socket.LocalEndPoint!;
            socket.SetSocketOption(
                socket.AddressFamily == AddressFamily.InterNetworkV6 ? SocketOptionLevel.IPv6 : SocketOptionLevel.IP,
                SocketOptionName.PacketInformation,
                true);
            _ListenerName = listenerName;
            _Handler = handler;
            OpenNfsServerInstrumentation.ListenerStarted(listenerName);
            _ReceiveLoop = ReceiveLoopAsync();
        }

        internal int Port => _LocalEndPoint.Port;

        internal static RpcUdpServerHost Start(
            string listenerAddress,
            int port,
            string listenerName,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            IPAddress address = ResolveBindAddress(listenerAddress);
            Socket socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(address, port));
                return new RpcUdpServerHost(socket, listenerName, handler);
            }
            catch (Exception)
            {
                socket.Dispose();
                throw;
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await _Stopping.CancelAsync().ConfigureAwait(false);
            _Socket.Dispose();
            await _ReceiveLoop.ConfigureAwait(false);

            // The calls still running end by the cancellation; taking every slot waits for them.
            for (int index = 0; index < MaximumConcurrentCalls; index++)
            {
                await _Slots.WaitAsync().ConfigureAwait(false);
            }

            _Slots.Dispose();
            _Stopping.Dispose();
            OpenNfsServerInstrumentation.ListenerStopped(_ListenerName);
        }

        internal static IPAddress ResolveBindAddress(string listenerAddress)
        {
            if (IPAddress.TryParse(listenerAddress, out IPAddress? parsed))
            {
                return parsed;
            }

            IPAddress[] resolved = Dns.GetHostAddresses(listenerAddress);
            for (int index = 0; index < resolved.Length; index++)
            {
                if (resolved[index].AddressFamily == AddressFamily.InterNetwork)
                {
                    return resolved[index];
                }
            }

            return resolved.Length > 0
                ? resolved[0]
                : throw new InvalidOperationException("The listener address '" + listenerAddress + "' could not be resolved to any bindable IP address.");
        }

        private async Task ReceiveLoopAsync()
        {
            byte[] buffer = new byte[MaximumCallLength];
            IPEndPoint any = new IPEndPoint(_LocalEndPoint.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
            while (!_Stopping.IsCancellationRequested)
            {
                SocketReceiveMessageFromResult received;
                try
                {
                    received = await _Socket.ReceiveMessageFromAsync(buffer, SocketFlags.None, any, _Stopping.Token).ConfigureAwait(false);
                    await _Slots.WaitAsync(_Stopping.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException || exception is ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    // An ICMP error for an earlier reply, or a datagram longer than the buffer, must not end the listener.
                    if (!await RpcAcceptLoopSupport.DelayAfterAcceptFailureAsync(_Stopping.Token).ConfigureAwait(false))
                    {
                        return;
                    }

                    continue;
                }

                _ = ServeAsync(buffer.AsSpan(0, received.ReceivedBytes).ToArray(), (IPEndPoint)received.RemoteEndPoint, received.PacketInformation.Address);
            }
        }

        private async Task ServeAsync(byte[] datagram, IPEndPoint remote, IPAddress? destination)
        {
            try
            {
                await Task.Yield();
                OpenNfsServerInstrumentation.BeginConnectionScope();
                RpcMessageEnvelope? request = RpcCallHeaderDecoder.Decode(datagram, out RpcMessageEnvelope? rejection);
                RpcMessageEnvelope reply = rejection ?? await HandleAsync(request!, remote, destination).ConfigureAwait(false);
                if (!RpcNoReply.IsNoReply(reply))
                {
                    await _Socket.SendToAsync(RpcMessageCodec.Encode(reply), SocketFlags.None, remote, _Stopping.Token).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is XdrDataException
                || exception is InvalidDataException
                || exception is SocketException
                || exception is OperationCanceledException
                || exception is ObjectDisposedException)
            {
                // Not a call, or nobody left to answer. The client sends its call again.
            }
            finally
            {
                _Slots.Release();
            }
        }

        private async Task<RpcMessageEnvelope> HandleAsync(RpcMessageEnvelope request, IPEndPoint remote, IPAddress? destination)
        {
            if (request.Header.body?.mtype != msg_type.CALL || request.Header.body.cbody is null)
            {
                throw new InvalidDataException("The datagram is not an RPC call.");
            }

            RpcConnectionInfo connection = new RpcConnectionInfo(
                RpcTransportProtocol.Udp,
                remote,
                destination is null ? _LocalEndPoint : new IPEndPoint(destination, _LocalEndPoint.Port));
            try
            {
                return await _Handler(new RpcMessageEnvelope(request.Header, request.ProcedurePayload, remote.ToString(), connection), _Stopping.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.SYSTEM_ERR);
            }
        }
    }
}
