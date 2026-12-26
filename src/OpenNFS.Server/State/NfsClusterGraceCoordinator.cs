namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Host-facing, protocol-neutral control of the cluster-wide grace period. When any instance of a cluster restarts
    /// or dies, the host reports it here; the coordinator captures that instance's state in the shared
    /// <see cref="INfsStateStore"/> as reclaim records and puts every instance sharing the store into grace, so a client
    /// that fails over to a surviving instance can reclaim there (RFC 7530 sections 9.6.2 and 9.6.3).
    /// </summary>
    /// <remarks>
    /// Every instance reads the grace period from the store before it decides an OPEN or LOCK, so no in-process
    /// notification is needed: one coordinator call on any node is enough. The coordinator is thread safe and holds no
    /// state of its own besides the store and the clock.
    /// </remarks>
    public sealed class NfsClusterGraceCoordinator
    {
        private readonly INfsStateStore _Store;
        private readonly Func<DateTimeOffset> _UtcNow;
        private readonly TimeSpan _DefaultDuration;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsClusterGraceCoordinator"/> class.
        /// </summary>
        /// <param name="store">The store every instance of the cluster shares.</param>
        /// <param name="defaultDuration">
        /// Grace period used when a call does not name one. Default value: <see cref="NfsStateSettings.DefaultGracePeriod"/> (5 minutes).
        /// Minimum value: greater than zero. Maximum value: <see cref="NfsStateSettings.MaximumGracePeriod"/>.
        /// </param>
        /// <param name="utcNow">Clock. Default value: <see cref="DateTimeOffset.UtcNow"/>. Instances of a cluster must have synchronized clocks.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="store"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="defaultDuration"/> is out of range.</exception>
        public NfsClusterGraceCoordinator(INfsStateStore store, TimeSpan? defaultDuration = null, Func<DateTimeOffset>? utcNow = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            TimeSpan duration = defaultDuration ?? NfsStateSettings.DefaultGracePeriod;
            ValidateDuration(duration, nameof(defaultDuration));
            _Store = store;
            _DefaultDuration = duration;
            _UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        /// <summary>
        /// Gets the store this coordinator controls.
        /// </summary>
        public INfsStateStore Store => _Store;

        /// <summary>
        /// Reports that an instance died. Its unexpired clients' opens and lock owners become reclaim records, all of its
        /// state is released, and every instance enters (or stays in) grace.
        /// </summary>
        /// <param name="instanceId">The failed instance.</param>
        /// <param name="duration">Grace period; null uses the coordinator default.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The resulting grace period.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="instanceId"/> is empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="duration"/> is out of range.</exception>
        public Task<NfsGracePeriod> ReportInstanceFailedAsync(string instanceId, TimeSpan? duration = null, CancellationToken cancellationToken = default)
        {
            NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            return BeginGraceAsync(NfsGraceReason.InstanceFailed, new[] { instanceId }, duration, cancellationToken);
        }

        /// <summary>
        /// Reports that an instance (re)started with a fresh in-memory state, for example a node that came back under its
        /// previous instance id. Whatever the store still holds for that id is captured for reclaim and released.
        /// Call this before the instance starts serving requests.
        /// </summary>
        /// <param name="instanceId">The restarted instance.</param>
        /// <param name="duration">Grace period; null uses the coordinator default.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The resulting grace period.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="instanceId"/> is empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="duration"/> is out of range.</exception>
        public Task<NfsGracePeriod> ReportInstanceRestartedAsync(string instanceId, TimeSpan? duration = null, CancellationToken cancellationToken = default)
        {
            NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            return BeginGraceAsync(NfsGraceReason.InstanceRestarted, new[] { instanceId }, duration, cancellationToken);
        }

        /// <summary>
        /// Starts (or extends) a cluster grace period, capturing the state of the named instances. Their NFSv3 clients become
        /// pending notifications, which <see cref="NfsStatusNotifier.SendPendingAsync"/> sends once the clients can reach a
        /// serving instance.
        /// </summary>
        /// <param name="reason">Why grace is starting.</param>
        /// <param name="instanceIds">Instances whose state is lost; may be empty to start grace without capturing.</param>
        /// <param name="duration">Grace period; null uses the coordinator default.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The resulting grace period.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instanceIds"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="duration"/> is out of range.</exception>
        public async Task<NfsGracePeriod> BeginGraceAsync(
            NfsGraceReason reason,
            IReadOnlyList<string> instanceIds,
            TimeSpan? duration = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(instanceIds);
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan resolvedDuration = duration ?? _DefaultDuration;
            ValidateDuration(resolvedDuration, nameof(duration));
            NfsGraceRequest request = new NfsGraceRequest(reason, instanceIds, _UtcNow(), resolvedDuration);
            NfsGracePeriod grace = await _Store.BeginGraceAsync(request, cancellationToken).ConfigureAwait(false);

            // The NFSv3 clients of those instances reclaim only when they are told to (SM_NOTIFY). Capturing them here, after
            // grace began, leaves nothing to do for whoever sends the notifications but NfsStatusNotifier.SendPendingAsync.
            await _Store.CaptureMonitoredClientsAsync(instanceIds, request.StartsUtc, cancellationToken).ConfigureAwait(false);
            return grace;
        }

        /// <summary>
        /// Returns the current grace period when it is still active; otherwise null.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The active grace period or null.</returns>
        public async Task<NfsGracePeriod?> GetActiveGracePeriodAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NfsGracePeriod? grace = await _Store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            return grace is not null && grace.IsActive(_UtcNow()) ? grace : null;
        }

        /// <summary>
        /// Returns true while the cluster is in grace.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when a grace period is active.</returns>
        public async Task<bool> IsInGraceAsync(CancellationToken cancellationToken = default)
        {
            return await GetActiveGracePeriodAsync(cancellationToken).ConfigureAwait(false) is not null;
        }

        /// <summary>
        /// Ends the current grace period early and discards every unused reclaim record. Later reclaims are refused
        /// with NFS4ERR_NO_GRACE.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when a grace period was ended.</returns>
        public async Task<bool> EndGraceAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NfsGracePeriod? grace = await _Store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            if (grace is null)
            {
                return false;
            }

            return await _Store.EndGraceAsync(grace.Generation, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Records that a client finished reclaiming (for example after NFSv4.1 RECLAIM_COMPLETE, RFC 8881 section 8.4.2).
        /// Its remaining reclaim records are discarded. When <paramref name="endGraceWhenAllComplete"/> is true and no
        /// client has reclaim records left, the grace period ends early, as RFC 8881 section 8.4.2.1 permits.
        /// </summary>
        /// <param name="clientIdentity">The stable client identity (see <see cref="NfsStateClient.Identity"/>).</param>
        /// <param name="endGraceWhenAllComplete">True to end grace once nothing is left to reclaim. Default value: <c>false</c>.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of client identities that still have reclaim records.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="clientIdentity"/> is empty.</exception>
        public async Task<int> CompleteClientReclaimAsync(string clientIdentity, bool endGraceWhenAllComplete = false, CancellationToken cancellationToken = default)
        {
            NfsStateGuard.RequireText(clientIdentity, nameof(clientIdentity));
            cancellationToken.ThrowIfCancellationRequested();
            int remaining = await _Store.CompleteReclaimAsync(clientIdentity, cancellationToken).ConfigureAwait(false);
            if (remaining == 0 && endGraceWhenAllComplete)
            {
                await EndGraceAsync(cancellationToken).ConfigureAwait(false);
            }

            return remaining;
        }

        /// <summary>
        /// Removes every client whose lease ended, with its state. Hosts may call this periodically; each instance also
        /// sweeps on its own once per lease period.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The removed client records.</returns>
        public Task<IReadOnlyList<NfsStateClient>> RemoveExpiredClientsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _Store.RemoveExpiredClientsAsync(_UtcNow(), cancellationToken);
        }

        private static void ValidateDuration(TimeSpan duration, string parameterName)
        {
            if (duration <= TimeSpan.Zero || duration > NfsStateSettings.MaximumGracePeriod)
            {
                throw new ArgumentOutOfRangeException(parameterName, duration, "The grace period must be greater than zero and at most one day.");
            }
        }
    }
}
