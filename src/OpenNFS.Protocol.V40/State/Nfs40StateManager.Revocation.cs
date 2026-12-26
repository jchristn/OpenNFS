namespace OpenNFS.Protocol.V40.State
{
    using System;
    using System.Collections.Generic;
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
        /// Revokes state. Store writes and host lock releases are queued for the caller to run.
        /// </summary>
        /// <param name="revocation">What to revoke.</param>
        /// <returns>What was revoked.</returns>
        internal NfsStateRevocationResult Revoke(NfsStateRevocation revocation)
        {
            ArgumentNullException.ThrowIfNull(revocation);
            int opens = 0;
            int locks = 0;
            int delegations = 0;
            lock (_syncRoot)
            {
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
