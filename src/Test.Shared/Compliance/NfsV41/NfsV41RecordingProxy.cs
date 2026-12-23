namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// A loopback TCP proxy between an NFSv4.1 client and server that forwards every byte unchanged and decodes each
    /// NFSv4 COMPOUND call it sees, so client compliance cases can check what the client put on the wire. Every
    /// accepted connection gets its own upstream connection and connection index. Thread safe.
    /// </summary>
    internal sealed class NfsV41RecordingProxy : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly int _UpstreamPort;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly List<NfsV41RecordedCall> _Calls = new List<NfsV41RecordedCall>();
        private readonly List<TcpClient> _Sockets = new List<TcpClient>();
        private readonly List<Task> _Tasks = new List<Task>();
        private readonly object _Gate = new object();
        private readonly Task _AcceptTask;
        private int _Connections;

        private NfsV41RecordingProxy(int upstreamPort)
        {
            _UpstreamPort = upstreamPort;
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _AcceptTask = Task.Run(() => AcceptLoopAsync(_Stop.Token));
        }

        /// <summary>Gets the loopback port clients connect to.</summary>
        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        /// <summary>Starts a proxy in front of a loopback server port.</summary>
        /// <param name="upstreamPort">Server port.</param>
        /// <returns>The proxy.</returns>
        internal static NfsV41RecordingProxy Start(int upstreamPort)
        {
            return new NfsV41RecordingProxy(upstreamPort);
        }

        /// <summary>Gets a snapshot of the recorded COMPOUND calls in arrival order.</summary>
        /// <returns>The calls.</returns>
        internal IReadOnlyList<NfsV41RecordedCall> Calls()
        {
            lock (_Gate)
            {
                return _Calls.ToArray();
            }
        }

        /// <summary>Drops every connection, as a network failure would.</summary>
        internal void DropConnections()
        {
            lock (_Gate)
            {
                foreach (TcpClient socket in _Sockets)
                {
                    socket.Dispose();
                }

                _Sockets.Clear();
            }
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient downstream;
                try
                {
                    downstream = await _Listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                TcpClient upstream = new TcpClient();
                await upstream.ConnectAsync(IPAddress.Loopback, _UpstreamPort, cancellationToken).ConfigureAwait(false);
                int index = Interlocked.Increment(ref _Connections) - 1;
                lock (_Gate)
                {
                    _Sockets.Add(downstream);
                    _Sockets.Add(upstream);
                    _Tasks.Add(PumpCallsAsync(downstream.GetStream(), upstream.GetStream(), index, cancellationToken));
                    _Tasks.Add(CopyAsync(upstream.GetStream(), downstream.GetStream(), cancellationToken));
                }
            }
        }

        private async Task PumpCallsAsync(Stream source, Stream destination, int connection, CancellationToken cancellationToken)
        {
            MemoryStream record = new MemoryStream();
            byte[] header = new byte[4];
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await source.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
                    uint mark = BinaryPrimitives.ReadUInt32BigEndian(header);
                    int length = (int)(mark & 0x7FFFFFFFU);
                    byte[] fragment = new byte[length];
                    await source.ReadExactlyAsync(fragment, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(fragment, cancellationToken).ConfigureAwait(false);
                    await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
                    record.Write(fragment, 0, fragment.Length);
                    if ((mark & 0x80000000U) != 0U)
                    {
                        Record(record.ToArray(), connection);
                        record.SetLength(0);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is ObjectDisposedException || exception is EndOfStreamException || exception is SocketException)
            {
                // The connection ended.
            }
        }

        private void Record(byte[] message, int connection)
        {
            RpcMessageEnvelope envelope;
            try
            {
                envelope = RpcMessageCodec.Decode(message);
            }
            catch (XdrDataException)
            {
                return;
            }

            call_body? call = envelope.Header.body?.cbody;
            if (call is null || call.prog != 100003U || call.vers != 4U)
            {
                return;
            }

            COMPOUND4args? arguments = null;
            if (call.proc == 1U)
            {
                try
                {
                    arguments = COMPOUND4args.ReadFrom(new XdrReader(envelope.ProcedurePayload));
                }
                catch (XdrDataException)
                {
                    arguments = null;
                }
            }

            lock (_Gate)
            {
                _Calls.Add(new NfsV41RecordedCall(connection, call.proc, arguments));
            }
        }

        private static async Task CopyAsync(Stream source, Stream destination, CancellationToken cancellationToken)
        {
            try
            {
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is ObjectDisposedException || exception is SocketException)
            {
                // The connection ended.
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            _Listener.Stop();
            DropConnections();
            Task[] tasks;
            lock (_Gate)
            {
                tasks = _Tasks.ToArray();
            }

            try
            {
                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await _AcceptTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The pumps stop with their sockets; a slow one does not hold up the case.
            }

            _Stop.Dispose();
        }
    }
}
