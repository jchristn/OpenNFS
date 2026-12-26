namespace OpenNFS.Protocol.V40.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;

    /// <summary>
    /// Administrative revocation (RFC 7530 Section 9.8): the stateid answers NFS4ERR_ADMIN_REVOKED from then on. NFSv4.0 has no
    /// way to tell the client before it uses the stateid.
    /// </summary>
    internal sealed partial class Nfs40StateManager
    {
        // The lock owner is kept for its seqid (RFC 7530 9.1.7); an open's owner is found through _closedStateOwners.
        private readonly Dictionary<string, LockOwnerRecord?> _revokedStates = new Dictionary<string, LockOwnerRecord?>(StringComparer.Ordinal);
        private readonly Queue<string> _revokedStateOrder = new Queue<string>();

        /// <summary>
        /// Held while a revocation runs, until the host and the state store have let go of the locks too.
        /// </summary>
        internal SemaphoreSlim RevocationGate { get; } = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Waits for a revocation that is under way. A LOCK does before it asks the host: an owner may lock again as soon as its
        /// lock is revoked, and the release of the old lock must not take the new one along.
        /// </summary>
        internal async Task WaitForRevocationAsync(CancellationToken cancellationToken)
        {
            await RevocationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            RevocationGate.Release();
        }

        /// <summary>
        /// Revokes state. Store writes are queued; the caller runs the host lock releases, holding <see cref="RevocationGate"/>.
        /// </summary>
        /// <param name="revocation">What to revoke.</param>
        /// <param name="releases">The locks to release with the host.</param>
        /// <returns>What was revoked.</returns>
        internal NfsStateRevocationResult Revoke(NfsStateRevocation revocation, out IReadOnlyList<Nfs40ExpiredLockCleanup> releases)
        {
            ArgumentNullException.ThrowIfNull(revocation);
            int opens = 0;
            int locks = 0;
            int delegations = 0;
            lock (_syncRoot)
            {
                int queuedBefore = _pendingExpiredLockCleanups.Count;
                foreach (OpenStateRecord open in new List<OpenStateRecord>(_statesByToken.Values))
                {
                    bool matches = revocation.OpenKey is not null
                        ? string.Equals(CreateOpenStoreKey(open.TokenKey), revocation.OpenKey, StringComparison.Ordinal)
                        : revocation.OwnerKey is null && string.Equals(open.Owner.Client.StoreKey, revocation.ClientKey, StringComparison.Ordinal);
                    if (!matches)
                    {
                        continue;
                    }

                    foreach (string lockKey in new List<string>(open.LockStateKeys))
                    {
                        locks += RevokeLockUnlocked(lockKey);
                    }

                    RememberRevokedStateUnlocked(open.TokenKey, null);
                    RememberClosedStateUnlocked(open);
                    RemoveOpenStateUnlocked(open);
                    opens++;
                }

                if (revocation.OwnerKey is not null)
                {
                    foreach (LockStateRecord held in new List<LockStateRecord>(_lockStatesByToken.Values))
                    {
                        if (held.HasActiveLocks
                            && string.Equals(held.Owner.OwnerKey, revocation.OwnerKey, StringComparison.Ordinal)
                            && string.Equals(held.Owner.Client.StoreKey, revocation.ClientKey, StringComparison.Ordinal)
                            && NfsStateFileKeys.AreSame(held.FileKey, revocation.FileKey!))
                        {
                            locks += RevokeLockUnlocked(held.TokenKey);
                        }
                    }
                }
                else if (revocation.ClientKey is not null)
                {
                    foreach (DelegationStateRecord delegation in new List<DelegationStateRecord>(_delegationStatesByToken.Values))
                    {
                        if (string.Equals(delegation.Client.StoreKey, revocation.ClientKey, StringComparison.Ordinal))
                        {
                            RememberRevokedStateUnlocked(delegation.TokenKey, null);
                            RemoveDelegationStateUnlocked(delegation.TokenKey);
                            delegations++;
                        }
                    }
                }

                // Taken off the queue, which any COMPOUND empties without the gate.
                releases = _pendingExpiredLockCleanups.GetRange(queuedBefore, _pendingExpiredLockCleanups.Count - queuedBefore);
                _pendingExpiredLockCleanups.RemoveRange(queuedBefore, releases.Count);
            }

            return new NfsStateRevocationResult(opens, locks, delegations);
        }

        private int RevokeLockUnlocked(string stateKey)
        {
            if (!_lockStatesByToken.TryGetValue(stateKey, out LockStateRecord? lockState))
            {
                return 0;
            }

            QueueLockReleasesUnlocked(lockState);
            RememberRevokedStateUnlocked(stateKey, lockState.Owner);
            RemoveLockStateUnlocked(stateKey);
            return 1;
        }

        private void QueueLockReleaseUnlocked(Nfs40PendingLockOperation granted)
        {
            if (granted.Target is not null)
            {
                _pendingExpiredLockCleanups.Add(new Nfs40ExpiredLockCleanup(
                    granted.Target,
                    granted.Client.ClientId,
                    granted.OwnerBytes,
                    granted.Offset,
                    granted.Length,
                    granted.Exclusive));
            }
        }

        private void RememberRevokedStateUnlocked(string stateKey, LockOwnerRecord? lockOwner)
        {
            if (_revokedStates.TryAdd(stateKey, lockOwner))
            {
                _revokedStateOrder.Enqueue(stateKey);
                while (_revokedStateOrder.Count > MaximumRememberedExpiredStateTokens)
                {
                    _revokedStates.Remove(_revokedStateOrder.Dequeue());
                }
            }
        }
    }
}
