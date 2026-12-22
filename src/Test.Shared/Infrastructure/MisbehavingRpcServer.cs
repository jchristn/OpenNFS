namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A fake ONC RPC server on 127.0.0.1 (ephemeral port) that runs a test script for every accepted connection so client
    /// tests can face wrong xids, truncated or garbage records, huge fragment headers, fragment floods, stalls, and resets.
    /// After the script returns the server keeps reading (and discarding) until the client closes the connection, so a script
    /// that returns without replying is a stall, and <see cref="WaitForAllClosedAsync"/> tells whether the client let go.
    /// </summary>
    internal sealed class MisbehavingRpcServer : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly Func<MisbehavingRpcServerConnection, CancellationToken, Task> _Script;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly List<MisbehavingRpcServerConnection> _Connections = new List<MisbehavingRpcServerConnection>();
        private readonly List<Task> _ConnectionTasks = new List<Task>();
        private readonly List<Exception> _ScriptFailures = new List<Exception>();
        private readonly object _Sync = new object();
        private readonly Task _AcceptLoop;

        private MisbehavingRpcServer(TcpListener listener, Func<MisbehavingRpcServerConnection, CancellationToken, Task> script)
        {
            _Listener = listener;
            _Script = script;
            _AcceptLoop = Task.Run(() => AcceptLoopAsync(_Stop.Token));
        }

        /// <summary>
        /// Gets the listening port.
        /// </summary>
        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        /// <summary>
        /// Gets the number of accepted connections.
        /// </summary>
        internal int AcceptedCount
        {
            get
            {
                lock (_Sync)
                {
                    return _Connections.Count;
                }
            }
        }

        /// <summary>
        /// Gets a snapshot of the accepted connections.
        /// </summary>
        internal IReadOnlyList<MisbehavingRpcServerConnection> Connections
        {
            get
            {
                lock (_Sync)
                {
                    return _Connections.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets the exceptions thrown by connection scripts (a script bug, not a client failure).
        /// </summary>
        internal IReadOnlyList<Exception> ScriptFailures
        {
            get
            {
                lock (_Sync)
                {
                    return _ScriptFailures.ToArray();
                }
            }
        }

        /// <summary>
        /// Starts a server that runs <paramref name="script"/> for every accepted connection.
        /// </summary>
        internal static MisbehavingRpcServer Start(Func<MisbehavingRpcServerConnection, CancellationToken, Task> script)
        {
            ArgumentNullException.ThrowIfNull(script);
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return new MisbehavingRpcServer(listener, script);
        }

        /// <summary>
        /// Waits until every accepted connection is closed, or the timeout elapses.
        /// </summary>
        /// <returns>True when every connection closed in time.</returns>
        internal async Task<bool> WaitForAllClosedAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            List<Task> closed = new List<Task>();
            foreach (MisbehavingRpcServerConnection connection in Connections)
            {
                closed.Add(connection.Closed);
            }

            if (closed.Count == 0)
            {
                return true;
            }

            Task all = Task.WhenAll(closed);
            Task finished = await Task.WhenAny(all, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            return finished == all;
        }

        /// <summary>
        /// Stops the listener, closes every connection, and waits for the per-connection tasks.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            try
            {
                _Listener.Stop();
            }
            catch (Exception)
            {
            }

            Task[] tasks;
            lock (_Sync)
            {
                foreach (MisbehavingRpcServerConnection connection in _Connections)
                {
                    connection.Dispose();
                }

                tasks = _ConnectionTasks.ToArray();
            }

            try
            {
                await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
                await Task.WhenAny(_AcceptLoop, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            _Stop.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _Listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }

                lock (_Sync)
                {
                    MisbehavingRpcServerConnection connection = new MisbehavingRpcServerConnection(_Connections.Count, client);
                    _Connections.Add(connection);
                    _ConnectionTasks.Add(Task.Run(() => RunConnectionAsync(connection, cancellationToken)));
                }
            }
        }

        private async Task RunConnectionAsync(MisbehavingRpcServerConnection connection, CancellationToken cancellationToken)
        {
            try
            {
                await _Script(connection, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                lock (_Sync)
                {
                    _ScriptFailures.Add(exception);
                }
            }

            try
            {
                await connection.DrainUntilClosedAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
            finally
            {
                connection.Dispose();
            }
        }
    }
}
