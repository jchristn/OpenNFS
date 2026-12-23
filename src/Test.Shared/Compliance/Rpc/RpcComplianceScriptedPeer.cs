namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// A loopback TCP RPC peer for client-side compliance cases: it records every call it receives and answers each with
    /// the encoded message a script returns (or nothing, when the script returns null), split into fragments of a chosen size.
    /// </summary>
    internal sealed class RpcComplianceScriptedPeer : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly Func<RpcMessageEnvelope, byte[]?> _Script;
        private readonly int _FragmentSize;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly ConcurrentQueue<RpcMessageEnvelope> _Calls = new ConcurrentQueue<RpcMessageEnvelope>();
        private readonly Task _AcceptLoop;

        private RpcComplianceScriptedPeer(Func<RpcMessageEnvelope, byte[]?> script, int fragmentSize)
        {
            _Script = script;
            _FragmentSize = fragmentSize;
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _AcceptLoop = AcceptLoopAsync(_Stop.Token);
        }

        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        internal IReadOnlyList<RpcMessageEnvelope> Calls => _Calls.ToArray();

        /// <summary>Starts a peer.</summary>
        /// <param name="script">Builds the encoded reply message for a call; null sends nothing.</param>
        /// <param name="fragmentSize">Maximum fragment payload of each reply record.</param>
        internal static RpcComplianceScriptedPeer Start(Func<RpcMessageEnvelope, byte[]?> script, int fragmentSize = 32768)
        {
            ArgumentNullException.ThrowIfNull(script);
            return new RpcComplianceScriptedPeer(script, fragmentSize);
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
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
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
                NetworkStream stream = client.GetStream();
                RpcTcpTransport transport = new RpcTcpTransport(stream);
                try
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        RpcMessageEnvelope call = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                        _Calls.Enqueue(call);
                        byte[]? reply = _Script(call);
                        if (reply is null)
                        {
                            continue;
                        }

                        byte[] framed = RecordMarkingCodec.EncodeMessage(reply, _FragmentSize);
                        await stream.WriteAsync(framed, cancellationToken).ConfigureAwait(false);
                        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is ObjectDisposedException || exception is InvalidDataException)
                {
                }
            }
        }
    }
}
