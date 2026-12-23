namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// A loopback TCP listener that answers port mapper and rpcbind calls with an <see cref="RpcBindService"/>, the way a
    /// host would put the service behind port 111, so OpenNFS.Client can discover ports through it.
    /// </summary>
    internal sealed class RpcBindComplianceTcpListener : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly RpcBindService _Service;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly Task _AcceptLoop;
        private int _Calls;

        private RpcBindComplianceTcpListener(RpcBindService service)
        {
            _Service = service;
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _AcceptLoop = AcceptLoopAsync(_Stop.Token);
        }

        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        internal int Calls => Volatile.Read(ref _Calls);

        internal static RpcBindComplianceTcpListener Start(RpcBindService service)
        {
            ArgumentNullException.ThrowIfNull(service);
            return new RpcBindComplianceTcpListener(service);
        }

        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            _Listener.Stop();
            try
            {
                await _AcceptLoop.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            _Stop.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            List<Task> connections = new List<Task>();
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    TcpClient client = await _Listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                    connections.Add(ServeAsync(client, cancellationToken));
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException || exception is SocketException || exception is ObjectDisposedException)
            {
            }

            try
            {
                await Task.WhenAll(connections).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
        {
            using (client)
            {
                RpcTcpTransport transport = new RpcTcpTransport(client.GetStream());
                RpcConnectionInfo connection = new RpcConnectionInfo(
                    RpcTransportProtocol.Tcp,
                    client.Client.RemoteEndPoint as IPEndPoint,
                    client.Client.LocalEndPoint as IPEndPoint);
                try
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        RpcMessageEnvelope call = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                        Interlocked.Increment(ref _Calls);
                        RpcMessageEnvelope received = new RpcMessageEnvelope(call.Header, call.ProcedurePayload, null, connection);
                        await transport.SendAsync(_Service.Dispatch(received), cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is ObjectDisposedException || exception is InvalidDataException)
                {
                }
            }
        }
    }
}
