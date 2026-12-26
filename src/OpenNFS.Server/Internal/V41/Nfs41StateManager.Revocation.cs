namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;

    /// <summary>
    /// Administrative revocation (RFC 8881 Section 8.5): the stateid answers NFS4ERR_ADMIN_REVOKED and SEQUENCE reports
    /// SEQ4_STATUS_ADMIN_STATE_REVOKED until the client frees it with FREE_STATEID, unless the host turned that off.
    /// </summary>
    internal sealed partial class Nfs41StateManager
    {
        // Zero when the host does not want clients told through SEQUENCE.
        private readonly uint _AdministrativeRevocationFlag;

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
        internal NfsStateRevocationResult Revoke(NfsStateRevocation revocation, out IReadOnlyList<Nfs41HostLockRelease> releases)
        {
            ArgumentNullException.ThrowIfNull(revocation);
            int opens = 0;
            int locks = 0;
            int delegations = 0;
            lock (_Gate)
            {
                int queuedBefore = _PendingHostReleases.Count;
                foreach (Nfs41ClientRecord client in _ClientsById.Values)
                {
                    if (revocation.ClientKey is not null && !string.Equals(client.StoreKey, revocation.ClientKey, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (Nfs41StateRecord state in new List<Nfs41StateRecord>(client.States.Values))
                    {
                        // An open takes its locks along, so a lock may be revoked by the time the loop reaches it.
                        if (state.IsRevoked || !Matches(revocation, state))
                        {
                            continue;
                        }

                        switch (state)
                        {
                            case Nfs41OpenStateRecord open:
                                foreach (Nfs41LockStateRecord held in new List<Nfs41LockStateRecord>(open.LockStates))
                                {
                                    RevokeLockUnlocked(held);
                                    locks++;
                                }

                                DetachOpenFromFileUnlocked(open);
                                opens++;
                                break;
                            case Nfs41LockStateRecord lockState:
                                RevokeLockUnlocked(lockState);
                                locks++;
                                break;
                            case Nfs41DelegationStateRecord delegation:
                                DetachDelegationUnlocked(delegation);
                                delegations++;
                                break;
                        }

                        state.RevokedStatus = nfsstat4.NFS4ERR_ADMIN_REVOKED;
                        client.RevocationFlags |= _AdministrativeRevocationFlag;
                    }
                }

                // Taken off the queue, which any COMPOUND empties without the gate.
                releases = _PendingHostReleases.GetRange(queuedBefore, _PendingHostReleases.Count - queuedBefore);
                _PendingHostReleases.RemoveRange(queuedBefore, releases.Count);
            }

            return new NfsStateRevocationResult(opens, locks, delegations);
        }

        /// <summary>
        /// Returns whether a state was revoked, which can happen while the host is asked about a lock.
        /// </summary>
        internal bool IsRevoked(Nfs41StateRecord state)
        {
            ArgumentNullException.ThrowIfNull(state);
            lock (_Gate)
            {
                return state.IsRevoked;
            }
        }

        /// <summary>
        /// Returns how many revoked stateids the clients have still to free.
        /// </summary>
        internal int GetRevokedStateCount()
        {
            int count = 0;
            lock (_Gate)
            {
                foreach (Nfs41ClientRecord client in _ClientsById.Values)
                {
                    foreach (Nfs41StateRecord state in client.States.Values)
                    {
                        count += state.IsRevoked ? 1 : 0;
                    }
                }
            }

            return count;
        }

        private bool Matches(NfsStateRevocation revocation, Nfs41StateRecord state)
        {
            if (revocation.OpenKey is not null)
            {
                return state is Nfs41OpenStateRecord && string.Equals(_Bridge.CreateOpenKey(state.OtherKey), revocation.OpenKey, StringComparison.Ordinal);
            }

            return revocation.OwnerKey is null
                || (state is Nfs41LockStateRecord lockState
                    && lockState.Locks.Count > 0
                    && string.Equals(lockState.Owner.Key, revocation.OwnerKey, StringComparison.Ordinal)
                    && NfsStateFileKeys.AreSame(lockState.OpenState.Handle.StoreFileKey, revocation.FileKey!));
        }

        private void RevokeLockUnlocked(Nfs41LockStateRecord lockState)
        {
            QueueHostReleasesUnlocked(lockState);
            lockState.Locks.Clear();
            DetachLockFromFileUnlocked(lockState);
            // The open forgets it, so that the owner's next LOCK gets a new stateid. The client still has it, to be told and to
            // free it.
            lockState.OpenState.LockStates.Remove(lockState);
            lockState.RevokedStatus = nfsstat4.NFS4ERR_ADMIN_REVOKED;
        }

        /// <summary>
        /// FREE_STATEID of a revoked stateid. Everything else about it went when it was revoked; its owner may hold new state on
        /// the same file, which must stay.
        /// </summary>
        private void FreeRevokedUnlocked(Nfs41ClientRecord client, Nfs41StateRecord state)
        {
            client.States.Remove(state.OtherKey);
            uint flags = 0U;
            foreach (Nfs41StateRecord remaining in new List<Nfs41StateRecord>(client.States.Values))
            {
                if (!remaining.IsRevoked)
                {
                    continue;
                }

                if (remaining is Nfs41LockStateRecord lockState && ReferenceEquals(lockState.OpenState, state))
                {
                    // The locks of a freed open mean nothing without it.
                    client.States.Remove(remaining.OtherKey);
                    continue;
                }

                flags |= remaining.RevokedStatus == nfsstat4.NFS4ERR_DELEG_REVOKED
                    ? (uint)Nfs41Constants.SEQ4_STATUS_RECALLABLE_STATE_REVOKED
                    : _AdministrativeRevocationFlag;
            }

            client.RevocationFlags = flags;
        }
    }
}
