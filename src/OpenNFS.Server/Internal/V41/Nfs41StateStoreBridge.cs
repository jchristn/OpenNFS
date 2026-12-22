namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;

    /// <summary>
    /// The NFSv4.1 side of the shared state store (<see cref="INfsStateStore"/>, docs/clustering.md): the keys NFSv4.1
    /// writes, the queue of store writes made while the state lock is held, and the cached cluster grace period.
    /// </summary>
    /// <remarks>
    /// Writes that other instances only need eventually (client records, open updates and removals, lock owners) are
    /// queued under the state lock and run by <see cref="Nfs41StateManager.FlushStoreAsync"/> after each COMPOUND. Checks
    /// that decide a reply (<see cref="INfsStateStore.TryAddOpenAsync"/>, reclaim records, the grace period) are awaited
    /// directly by the operation.
    /// </remarks>
    internal sealed class Nfs41StateStoreBridge
    {
        /// <summary>The prefix of the NFSv4.1 client identity in the store: this, then the hex of co_ownerid.</summary>
        internal const string ClientIdentityPrefix = "nfs4.1:";

        /// <summary>The protocol recorded on NFSv4.1 client records.</summary>
        internal const string ProtocolTag = "nfs4.1";

        private const string CallerNamePrefix = "nfs41:";
        private const string OpenKeyInfix = "|open41|";

        private readonly object _Gate = new object();
        private readonly List<Func<CancellationToken, Task>> _PendingWork = new List<Func<CancellationToken, Task>>();
        private NfsGracePeriod? _Grace;

        internal Nfs41StateStoreBridge(NfsStateSettings settings, TimeSpan leaseTime)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Store = settings.ResolvedStore;
            InstanceId = settings.InstanceId;
            LeaseTime = leaseTime;

            // As for NFSv4.0: the store lease is the last renewal plus the lease plus a quarter lease, refreshed at most
            // every eighth of a lease.
            LeaseMargin = TimeSpan.FromTicks(leaseTime.Ticks / 4L);
            RenewScanInterval = TimeSpan.FromTicks(leaseTime.Ticks / 8L);
        }

        internal INfsStateStore Store { get; }

        internal string InstanceId { get; }

        internal TimeSpan LeaseTime { get; }

        internal TimeSpan LeaseMargin { get; }

        internal TimeSpan RenewScanInterval { get; }

        /// <summary>
        /// Gets the host lock owner's caller name for a client ID; the store client key of byte-range locks taken through
        /// the host lock path is built from it, so it is the same key as the client record's.
        /// </summary>
        internal static string CreateCallerName(ulong clientId)
        {
            return CallerNamePrefix + clientId.ToString("x16", CultureInfo.InvariantCulture);
        }

        internal static string CreateIdentity(Nfs41ClientRecord client)
        {
            ArgumentNullException.ThrowIfNull(client);
            return ClientIdentityPrefix + client.OwnerKey;
        }

        internal string CreateClientKey(ulong clientId)
        {
            return StateStoreNfsLocking.CreateClientKey(InstanceId, CreateCallerName(clientId));
        }

        internal string CreateOpenKey(string otherKey)
        {
            return InstanceId + OpenKeyInfix + otherKey;
        }

        internal void Enqueue(Func<CancellationToken, Task> work)
        {
            ArgumentNullException.ThrowIfNull(work);
            lock (_Gate)
            {
                _PendingWork.Add(work);
            }
        }

        internal Func<CancellationToken, Task>[] DrainWork()
        {
            lock (_Gate)
            {
                if (_PendingWork.Count == 0)
                {
                    return Array.Empty<Func<CancellationToken, Task>>();
                }

                Func<CancellationToken, Task>[] work = _PendingWork.ToArray();
                _PendingWork.Clear();
                return work;
            }
        }

        /// <summary>
        /// Gets the active cluster grace period, or null. A cached period that has ended is cleared and its end is
        /// written back to the store (RFC 8881 8.4.2).
        /// </summary>
        internal NfsGracePeriod? GetActiveGrace(DateTimeOffset now)
        {
            lock (_Gate)
            {
                NfsGracePeriod? grace = _Grace;
                if (grace is null)
                {
                    return null;
                }

                if (!grace.IsActive(now))
                {
                    _Grace = null;
                    long generation = grace.Generation;
                    _PendingWork.Add(async token => _ = await Store.EndGraceAsync(generation, token).ConfigureAwait(false));
                    return null;
                }

                return grace;
            }
        }

        internal async Task RefreshGraceAsync(CancellationToken cancellationToken)
        {
            NfsGracePeriod? grace = await Store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            lock (_Gate)
            {
                _Grace = grace;
            }
        }

        internal void ClearGrace(long generation)
        {
            lock (_Gate)
            {
                if (_Grace is not null && _Grace.Generation == generation)
                {
                    _Grace = null;
                }
            }
        }
    }
}
