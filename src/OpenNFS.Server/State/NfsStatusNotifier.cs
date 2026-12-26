namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Internal.StatusMonitor;

    /// <summary>
    /// Tells NFSv3 clients that a server restarted (SM_NOTIFY; X/Open XNFS Chapter 11), so that they reclaim their NLM locks.
    /// It works from the shared state store alone: the process that sends need not be the one the clients locked through,
    /// nor serve NFS at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without a notification an NFSv3 client never learns that its locks are gone, and goes on as if it held them while
    /// another client gets the same lock. After an instance died or restarted:
    /// </para>
    /// <list type="number">
    /// <item><description>Begin a grace period (<see cref="NfsClusterGraceCoordinator"/>), which also captures the instance's
    /// NFSv3 clients.</description></item>
    /// <item><description>Make sure the address the clients mounted leads to a serving instance.</description></item>
    /// <item><description>Call <see cref="SendPendingAsync"/>. The clients reclaim at once; the grace period must last long enough
    /// for it, because a client that is refused gives its lock up.</description></item>
    /// </list>
    /// <para>
    /// Two processes that send at the same time do no harm: a client ignores a state number it has already seen.
    /// The class is thread safe and holds no state besides the store and the settings.
    /// </para>
    /// </remarks>
    public sealed class NfsStatusNotifier
    {
        private readonly INfsStateStore _Store;
        private readonly NfsStatusNotifierSettings _Settings;
        private readonly Func<DateTimeOffset> _UtcNow;
        private readonly NsmNotifyClient _Client;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStatusNotifier"/> class.
        /// </summary>
        /// <param name="store">The store every instance of the cluster shares.</param>
        /// <param name="settings">How to send. Default value: a new <see cref="NfsStatusNotifierSettings"/>.</param>
        /// <param name="utcNow">Clock. Default value: <see cref="DateTimeOffset.UtcNow"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="store"/> is null.</exception>
        public NfsStatusNotifier(INfsStateStore store, NfsStatusNotifierSettings? settings = null, Func<DateTimeOffset>? utcNow = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            _Store = store;
            _Settings = settings ?? new NfsStatusNotifierSettings();
            _UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
            _Client = new NsmNotifyClient(_Settings);
        }

        /// <summary>
        /// Captures the clients of the named instances and sends every pending notification. For a host that begins its grace
        /// periods without <see cref="NfsClusterGraceCoordinator"/>, which captures them itself.
        /// </summary>
        /// <param name="instanceIds">The instances that lost their lock state.</param>
        /// <param name="cancellationToken">Cancellation token. What was not delivered stays pending in the store.</param>
        /// <returns>The outcome for every pending notification.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instanceIds"/> is null.</exception>
        public async Task<IReadOnlyList<NfsStatusNotificationResult>> NotifyClientsOfAsync(IReadOnlyList<string> instanceIds, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(instanceIds);
            await _Store.CaptureMonitoredClientsAsync(instanceIds, _UtcNow(), cancellationToken).ConfigureAwait(false);
            return await SendPendingAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends every notification pending in the store, also those of a process that died while sending, and retries each
        /// until its client answers or <see cref="NfsStatusNotifierSettings.RetryDuration"/> has passed since its capture. The
        /// task can therefore take that long; hosts normally run it in the background.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token. What was not delivered stays pending in the store.</param>
        /// <returns>The outcome for every notification.</returns>
        public async Task<IReadOnlyList<NfsStatusNotificationResult>> SendPendingAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<NfsStateClientNotification> pending = await _Store.GetClientNotificationsAsync(cancellationToken).ConfigureAwait(false);
            using SemaphoreSlim slots = new SemaphoreSlim(_Settings.MaximumParallelism, _Settings.MaximumParallelism);
            Task<NfsStatusNotificationResult>[] sends = new Task<NfsStatusNotificationResult>[pending.Count];
            for (int index = 0; index < pending.Count; index++)
            {
                sends[index] = SendAsync(pending[index], slots, cancellationToken);
            }

            return await Task.WhenAll(sends).ConfigureAwait(false);
        }

        private async Task<NfsStatusNotificationResult> SendAsync(NfsStateClientNotification notification, SemaphoreSlim slots, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = notification.CapturedUtc + _Settings.RetryDuration;
            TimeSpan delay = _Settings.FirstRetryDelay;
            IReadOnlyList<string> names = NamesFor(notification.Client);
            IPAddress address = IPAddress.Parse(notification.Client.ClientAddress);
            int attempts = 0;
            int nextName = 0;
            while (true)
            {
                string error;
                await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    attempts++;

                    // One call for each name. A client that recognizes the server by several of them acts on the first call and
                    // ignores the others, which carry the same state number.
                    for (; nextName < names.Count; nextName++)
                    {
                        await _Client.NotifyAsync(address, names[nextName], notification.State, cancellationToken).ConfigureAwait(false);
                    }

                    await _Store.CompleteClientNotificationAsync(notification, cancellationToken).ConfigureAwait(false);
                    return new NfsStatusNotificationResult(notification, delivered: true, attempts, lastError: null);
                }
                catch (Exception exception) when (NsmNotifyClient.IsCallFailure(exception))
                {
                    error = exception.Message;
                }
                finally
                {
                    slots.Release();
                }

                if (_UtcNow() + delay >= deadline)
                {
                    await _Store.CompleteClientNotificationAsync(notification, cancellationToken).ConfigureAwait(false);
                    return new NfsStatusNotificationResult(notification, delivered: false, attempts, error);
                }

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay = delay * 2 < _Settings.MaximumRetryDelay ? delay * 2 : _Settings.MaximumRetryDelay;
            }
        }

        private List<string> NamesFor(NfsStateMonitoredClient client)
        {
            List<string> names = new List<string>();
            if (client.ServerAddress is not null)
            {
                names.Add(client.ServerAddress);
            }

            foreach (string name in _Settings.ServerNames)
            {
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }

            if (names.Count == 0)
            {
                names.Add(Dns.GetHostName());
            }

            return names;
        }
    }
}
