namespace OpenNFS.Protocol.V3.Nlm
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
    using OpenNFS.Server.State;

    /// <summary>
    /// Records in the state store the clients that lock through this server, so the clients can be told to reclaim their
    /// locks after this process is gone (<see cref="NfsStatusNotifier"/>). It is the server side of what SM_MON is on a Linux
    /// server (X/Open XNFS Chapter 11).
    /// </summary>
    internal sealed class NlmClientMonitor
    {
        /// <summary>
        /// How long a record is trusted to still be in the store. A grace period another process began for this instance id
        /// takes the records away, and a client that locks after that needs a new one.
        /// </summary>
        internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

        private const int MaximumRememberedClients = 65536;
        private readonly OpenNfsServer _Server;
        private readonly Func<DateTimeOffset> _UtcNow;
        private readonly object _SyncRoot = new object();
        private readonly Dictionary<string, NfsStateMonitoredClient> _Recorded = new Dictionary<string, NfsStateMonitoredClient>(StringComparer.Ordinal);

        internal NlmClientMonitor(OpenNfsServer server, Func<DateTimeOffset>? utcNow = null)
        {
            ArgumentNullException.ThrowIfNull(server);
            _Server = server;
            _UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        /// <summary>
        /// Makes sure the store has a record of the client before it is granted a lock.
        /// </summary>
        /// <param name="connection">The connection the lock call came on.</param>
        /// <param name="callerName">The NLM caller name.</param>
        /// <param name="clientState">The NSM state number in the lock call.</param>
        /// <param name="reclaim">True for a reclaim, which always writes: the store took the earlier record when grace began.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>False when the client cannot be monitored, so it must not get a lock.</returns>
        internal async Task<bool> TryMonitorAsync(RpcConnectionInfo? connection, string callerName, int clientState, bool reclaim, CancellationToken cancellationToken)
        {
            IPAddress? clientAddress = connection?.RemoteEndPoint?.Address;
            if (clientAddress is null || string.IsNullOrWhiteSpace(callerName))
            {
                // Without an address there is nobody to notify.
                return true;
            }

            IPAddress? serverAddress = connection!.LocalEndPoint?.Address;
            DateTimeOffset now = _UtcNow();
            NfsStateMonitoredClient client = new NfsStateMonitoredClient(
                _Server.Settings.State.InstanceId,
                callerName,
                clientAddress.ToString(),
                serverAddress?.ToString(),
                clientState,
                now);
            lock (_SyncRoot)
            {
                if (!reclaim
                    && _Recorded.TryGetValue(client.Key, out NfsStateMonitoredClient? recorded)
                    && recorded.ClientState == clientState
                    && now - recorded.RecordedUtc < RefreshInterval)
                {
                    return true;
                }
            }

            try
            {
                await _Server.Settings.State.ResolvedStore.UpsertMonitoredClientAsync(client, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            lock (_SyncRoot)
            {
                if (_Recorded.Count >= MaximumRememberedClients)
                {
                    _Recorded.Clear();
                }

                _Recorded[client.Key] = client;
            }

            return true;
        }

        /// <summary>
        /// Forgets the records of a client that restarted, in memory and in the store.
        /// </summary>
        /// <param name="records">The records.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when they are gone.</returns>
        internal async Task ForgetAsync(IReadOnlyList<NfsStateMonitoredClient> records, CancellationToken cancellationToken)
        {
            lock (_SyncRoot)
            {
                for (int index = 0; index < records.Count; index++)
                {
                    _Recorded.Remove(records[index].Key);
                }
            }

            for (int index = 0; index < records.Count; index++)
            {
                await _Server.Settings.State.ResolvedStore.RemoveMonitoredClientAsync(records[index], cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Returns whether FREE_ALL from an address may release the locks of a client: not when the store knows the client, and
        /// only from other addresses. The procedure has no reply to say so (RFC 1813 6.2, it returns void).
        /// </summary>
        /// <param name="callerName">The name in the call.</param>
        /// <param name="sender">The address the call came from.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the locks may be released; also when the store keeps no such records.</returns>
        internal async Task<bool> MayFreeAsync(string callerName, IPAddress sender, CancellationToken cancellationToken)
        {
            string address = NfsStateMonitoredClient.Format(sender);
            IReadOnlyList<NfsStateMonitoredClient> known =
                await _Server.Settings.State.ResolvedStore.GetMonitoredClientsAsync(callerName, cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < known.Count; index++)
            {
                if (string.Equals(known[index].ClientAddress, address, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return known.Count == 0;
        }

        /// <summary>
        /// Finds the records a restart notification is about: the client's own name, sent from the address the client locked
        /// from, with another state number than the client had when it locked.
        /// </summary>
        /// <param name="callerName">The name in the notification.</param>
        /// <param name="sender">The address the notification came from.</param>
        /// <param name="newState">The state number in the notification.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The records, of every instance.</returns>
        internal async Task<IReadOnlyList<NfsStateMonitoredClient>> FindRestartedAsync(string callerName, IPAddress sender, int newState, CancellationToken cancellationToken)
        {
            string address = NfsStateMonitoredClient.Format(sender);
            IReadOnlyList<NfsStateMonitoredClient> candidates =
                await _Server.Settings.State.ResolvedStore.GetMonitoredClientsAsync(callerName, cancellationToken).ConfigureAwait(false);
            List<NfsStateMonitoredClient> restarted = new List<NfsStateMonitoredClient>();
            for (int index = 0; index < candidates.Count; index++)
            {
                // The same number means the client sent the notification again, after it had already locked anew.
                if (string.Equals(candidates[index].ClientAddress, address, StringComparison.Ordinal)
                    && candidates[index].ClientState != newState)
                {
                    restarted.Add(candidates[index]);
                }
            }

            return restarted;
        }
    }
}
