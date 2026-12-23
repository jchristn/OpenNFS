namespace OpenNFS.Protocol.V40.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.State;

    /// <summary>
    /// Open delegations (RFC 7530 Sections 10.2 to 10.4): grant, return, conflict detection, recall bookkeeping, and
    /// revocation. A delegation belongs to the client, is recorded in the state store, and is ended only by DELEGRETURN,
    /// revocation, or the end of the client's lease.
    /// </summary>
    internal sealed partial class Nfs40StateManager
    {
        private NfsDelegationSettings _delegationSettings = new NfsDelegationSettings();

        /// <summary>
        /// Gets or sets the delegation settings of the listener.
        /// </summary>
        internal NfsDelegationSettings DelegationSettings
        {
            get => _delegationSettings;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _delegationSettings = value;
            }
        }

        /// <summary>
        /// Gets the number of delegations held through this listener.
        /// </summary>
        internal int DelegationCount
        {
            get
            {
                lock (_syncRoot)
                {
                    return _delegationStatesByToken.Count;
                }
            }
        }

        /// <summary>
        /// Grants a delegation to the owner of an open that just succeeded, when nothing conflicts (RFC 7530 Section
        /// 10.4): the client's callback path answered CB_NULL, no other client holds a conflicting open or delegation, the
        /// limits allow it, and the state store records it. A reclaim (CLAIM_PREVIOUS with a delegation type, RFC 7530
        /// Section 10.2.1) is always granted, with the recall flag set when the callback path is not yet proven.
        /// </summary>
        /// <param name="openStateId">The stateid of the open.</param>
        /// <param name="delegationKind">The kind to grant.</param>
        /// <param name="fileHandle">The filehandle of the file, for CB_RECALL.</param>
        /// <param name="exportPath">The export path of the file.</param>
        /// <param name="sourcePath">The source path of the file.</param>
        /// <param name="change">The change attribute of the file at grant.</param>
        /// <param name="reclaim">True for a reclaim after a server restart.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The granted delegation, or a result without one.</returns>
        internal async Task<Nfs40DelegationTransitionResult> TryGrantDelegationAsync(
            stateid4? openStateId,
            NfsDelegationKind delegationKind,
            byte[] fileHandle,
            string exportPath,
            string sourcePath,
            ulong change,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            if (delegationKind != NfsDelegationKind.Read && delegationKind != NfsDelegationKind.Write)
            {
                return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
            }

            DateTimeOffset now = GetUtcNow();
            OpenStateRecord? openState;
            ClientRecord client;
            byte[] stateToken;
            bool recallAtGrant = false;

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 lookupStatus = LookupOpenStateUnlocked(openStateId, now, out openState);
                if (lookupStatus != nfsstat4.NFS4_OK || openState is null)
                {
                    return new Nfs40DelegationTransitionResult(lookupStatus);
                }

                client = openState.Owner.Client;
                if (FindClientDelegationUnlocked(client, openState.FileKey) is not null)
                {
                    // The client already holds a delegation of the file; no upgrade or downgrade is offered.
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                if (reclaim)
                {
                    // RFC 7530 10.2.1: the reclaimed delegation is granted, but recalled at once while the callback path is
                    // unproven, so the client writes back its state and returns it.
                    recallAtGrant = client.CallbackState != Nfs40CallbackState.Up || client.CallbackRequiresGss;
                }
                else if (!CanGrantDelegationUnlocked(client, openState, delegationKind))
                {
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                stateToken = CreateStateTokenUnlocked(_nextStateToken++);
            }

            await EnsureClientRegisteredAsync(client, cancellationToken).ConfigureAwait(false);
            string delegationKey = CreateDelegationStoreKey(Convert.ToHexString(stateToken));
            bool recorded = await _store.TryAddDelegationAsync(
                new NfsStateDelegation(delegationKey, openState.FileKey, client.StoreKey, _instanceId, delegationKind),
                now,
                cancellationToken).ConfigureAwait(false);
            if (!recorded)
            {
                if (!reclaim)
                {
                    // The store (another instance's state, or the host) refused the grant.
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                recallAtGrant = true;
            }

            lock (_syncRoot)
            {
                if (!_statesByToken.TryGetValue(openState.TokenKey, out OpenStateRecord? currentOpenState)
                    || !ReferenceEquals(currentOpenState, openState)
                    || (!reclaim && FindConflictingDelegationUnlocked(openState.FileKey, client.ClientId, delegationKind) is not null))
                {
                    if (recorded)
                    {
                        EnqueueStoreWorkUnlocked(token => _store.RemoveDelegationAsync(delegationKey, token));
                    }

                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK);
                }

                DelegationStateRecord delegation = new DelegationStateRecord(
                    stateToken,
                    openState.FileKey,
                    client,
                    delegationKind,
                    fileHandle,
                    exportPath,
                    sourcePath,
                    change,
                    now);
                if (recallAtGrant)
                {
                    delegation.RecallRequested = true;
                    delegation.RecallRequestedUtc = now;
                    delegation.RecallAcknowledged = true;
                }

                _delegationStatesByToken.Add(delegation.TokenKey, delegation);
                client.DelegationStateKeys.Add(delegation.TokenKey);
                client.LastRenewUtc = now;
                return new Nfs40DelegationTransitionResult(
                    nfsstat4.NFS4_OK,
                    new Nfs40DelegationState(
                        delegation.CreateStateId(),
                        delegation.Kind,
                        delegation.RecallRequested,
                        delegation.FileKey,
                        client.ClientId));
            }
        }

        /// <summary>
        /// DELEGRETURN (RFC 7530 Section 16.6): ends the delegation the stateid names. The stateid must name a delegation
        /// of the current file.
        /// </summary>
        /// <param name="delegationStateId">The delegation stateid.</param>
        /// <param name="fileKey">The key of the current file.</param>
        /// <returns>The returned delegation, or the error.</returns>
        internal Nfs40DelegationTransitionResult ReturnDelegation(stateid4? delegationStateId, string fileKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();

            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 lookupStatus = LookupDelegationStateUnlocked(delegationStateId, now, out DelegationStateRecord? delegation);
                if (lookupStatus != nfsstat4.NFS4_OK || delegation is null)
                {
                    return new Nfs40DelegationTransitionResult(lookupStatus);
                }

                if (!NfsStateFileKeys.AreSame(delegation.FileKey, fileKey))
                {
                    return new Nfs40DelegationTransitionResult(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                Nfs40DelegationState returned = new Nfs40DelegationState(
                    delegation.CreateStateId(),
                    delegation.Kind,
                    delegation.RecallRequested,
                    delegation.FileKey,
                    delegation.Client.ClientId);
                delegation.Client.LastRenewUtc = now;
                RemoveDelegationStateUnlocked(delegation.TokenKey);
                return new Nfs40DelegationTransitionResult(nfsstat4.NFS4_OK, returned);
            }
        }

        /// <summary>
        /// OPEN with CLAIM_DELEGATE_CUR (RFC 7530 Sections 10.4.4 and 16.16.5): checks that the stateid names a delegation
        /// of <paramref name="fileKey"/> held by <paramref name="clientId"/>. Such an open is valid during and after the
        /// grace period.
        /// </summary>
        /// <param name="delegationStateId">The delegate_stateid of the claim.</param>
        /// <param name="clientId">The client ID of the open-owner.</param>
        /// <param name="fileKey">The key of the file being opened.</param>
        /// <returns>NFS4_OK or the error for the claim.</returns>
        internal nfsstat4 ValidateDelegateCurrentClaim(stateid4? delegationStateId, ulong clientId, string fileKey)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                nfsstat4 status = LookupDelegationStateUnlocked(delegationStateId, now, out DelegationStateRecord? delegation);
                if (status != nfsstat4.NFS4_OK || delegation is null)
                {
                    return status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : status;
                }

                if (delegation.Client.ClientId != clientId || !NfsStateFileKeys.AreSame(delegation.FileKey, fileKey))
                {
                    return nfsstat4.NFS4ERR_BAD_STATEID;
                }

                delegation.Client.LastRenewUtc = now;
                return nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// Returns the delegations of other clients that an operation conflicts with (RFC 7530 Sections 10.4.1 and
        /// 10.4.4), marking each one for recall. An empty list means the operation may proceed.
        /// </summary>
        /// <param name="fileKey">The key of the file.</param>
        /// <param name="requestingClientId">The client doing the operation, or 0 when it cannot be identified (special
        /// stateids, REMOVE, RENAME, LINK, or a change made outside NFSv4.0): every delegation then conflicts.</param>
        /// <param name="writeDelegationsOnly">True for a read, which conflicts only with write delegations.</param>
        /// <returns>The outstanding conflicting delegations.</returns>
        internal IReadOnlyList<Nfs40DelegationRecallInfo> RequestConflictRecalls(string fileKey, ulong requestingClientId, bool writeDelegationsOnly)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                List<Nfs40DelegationRecallInfo>? recalls = null;
                foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
                {
                    if ((requestingClientId != 0UL && delegation.Client.ClientId == requestingClientId)
                        || !NfsStateFileKeys.AreSame(delegation.FileKey, fileKey)
                        || (writeDelegationsOnly && delegation.Kind != NfsDelegationKind.Write))
                    {
                        continue;
                    }

                    MarkRecallRequestedUnlocked(delegation, now);
                    recalls ??= new List<Nfs40DelegationRecallInfo>();
                    recalls.Add(new Nfs40DelegationRecallInfo(delegation));
                }

                return recalls is null ? Array.Empty<Nfs40DelegationRecallInfo>() : recalls;
            }
        }

        /// <summary>
        /// Returns the client that owns the open, lock, or delegation stateid, or 0 for a special stateid, a null stateid,
        /// or one the server does not know.
        /// </summary>
        /// <param name="stateId">The stateid.</param>
        /// <returns>The client ID, or 0.</returns>
        internal ulong GetStateIdClient(stateid4? stateId)
        {
            if (stateId?.other is not { Length: 12 } other || IsSpecialOther(other))
            {
                return 0UL;
            }

            string tokenKey = Convert.ToHexString(other);
            lock (_syncRoot)
            {
                if (_statesByToken.TryGetValue(tokenKey, out OpenStateRecord? openState))
                {
                    return openState.Owner.Client.ClientId;
                }

                if (_lockStatesByToken.TryGetValue(tokenKey, out LockStateRecord? lockState))
                {
                    return lockState.Owner.Client.ClientId;
                }

                if (_delegationStatesByToken.TryGetValue(tokenKey, out DelegationStateRecord? delegation))
                {
                    return delegation.Client.ClientId;
                }
            }

            return 0UL;
        }

        /// <summary>
        /// Marks for recall and returns the delegations of other clients that an OPEN with this share access and deny
        /// conflicts with (RFC 7530 Section 10.4).
        /// </summary>
        /// <param name="fileKey">The key of the file.</param>
        /// <param name="clientId">The client doing the OPEN.</param>
        /// <param name="shareAccess">The share access.</param>
        /// <param name="shareDeny">The share deny.</param>
        /// <returns>The conflicting delegations.</returns>
        internal IReadOnlyList<Nfs40DelegationRecallInfo> CollectOpenConflicts(string fileKey, ulong clientId, uint shareAccess, uint shareDeny)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                List<Nfs40DelegationRecallInfo>? recalls = CollectOpenConflictRecallsUnlocked(fileKey, clientId, shareAccess, shareDeny, now);
                return recalls is null ? Array.Empty<Nfs40DelegationRecallInfo>() : recalls;
            }
        }

        /// <summary>
        /// Returns the write delegation another client holds on the file, without recalling it (for CB_GETATTR).
        /// </summary>
        /// <param name="fileKey">The key of the file.</param>
        /// <param name="requestingClientId">The client doing GETATTR, or 0 when unknown.</param>
        /// <returns>The delegation, or null.</returns>
        internal Nfs40WriteDelegationSnapshot? FindForeignWriteDelegation(string fileKey, ulong requestingClientId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                CleanupExpiredClientsUnlocked(now);
                foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
                {
                    if (delegation.Kind == NfsDelegationKind.Write
                        && (requestingClientId == 0UL || delegation.Client.ClientId != requestingClientId)
                        && NfsStateFileKeys.AreSame(delegation.FileKey, fileKey))
                    {
                        return new Nfs40WriteDelegationSnapshot(
                            delegation.TokenKey,
                            delegation.Client.ClientId,
                            delegation.FileHandle,
                            delegation.GrantChange,
                            delegation.ReportedChange,
                            delegation.Modified,
                            delegation.RecallRequested);
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// Records the outcome of a CB_GETATTR (RFC 7530 Section 10.4.3): once the client reports a change value other
        /// than the one recorded at grant, the file counts as modified until the delegation ends, and every report
        /// returns a change value greater than the previous one.
        /// </summary>
        /// <param name="tokenKey">The delegation.</param>
        /// <param name="clientChange">The change value the client reported, or null when it reported none.</param>
        /// <param name="serverSizeDiffers">True when the client's size differs from the server's.</param>
        /// <param name="serverChange">The server's current change value.</param>
        /// <returns>The change value to report, or null when the file is not modified at the client.</returns>
        internal ulong? RecordCallbackAttributes(string tokenKey, ulong? clientChange, bool serverSizeDiffers, ulong serverChange)
        {
            lock (_syncRoot)
            {
                if (!_delegationStatesByToken.TryGetValue(tokenKey, out DelegationStateRecord? delegation))
                {
                    return null;
                }

                if (!delegation.Modified
                    && (serverSizeDiffers || (clientChange.HasValue && clientChange.Value != delegation.GrantChange)))
                {
                    delegation.Modified = true;
                }

                if (!delegation.Modified)
                {
                    return null;
                }

                ulong floor = Math.Max(delegation.ReportedChange, serverChange);
                delegation.ReportedChange = floor == ulong.MaxValue ? floor : floor + 1UL;
                return delegation.ReportedChange;
            }
        }

        /// <summary>
        /// Takes the delegations whose CB_RECALL is due: recall requested, not acknowledged, none in flight, and the last
        /// attempt at least <paramref name="retryInterval"/> ago. Each is marked in flight.
        /// </summary>
        /// <param name="retryInterval">The interval between attempts.</param>
        /// <returns>The recalls to send.</returns>
        internal IReadOnlyList<Nfs40DelegationRecallInfo> TakeDueRecalls(TimeSpan retryInterval)
        {
            DateTimeOffset now = GetUtcNow();
            lock (_syncRoot)
            {
                List<Nfs40DelegationRecallInfo>? due = null;
                foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
                {
                    if (!delegation.RecallRequested
                        || delegation.RecallAcknowledged
                        || delegation.RecallInFlight
                        || (delegation.LastRecallAttemptUtc.HasValue && now - delegation.LastRecallAttemptUtc.Value < retryInterval))
                    {
                        continue;
                    }

                    delegation.RecallInFlight = true;
                    delegation.LastRecallAttemptUtc = now;
                    delegation.RecallAttempts++;
                    due ??= new List<Nfs40DelegationRecallInfo>();
                    due.Add(new Nfs40DelegationRecallInfo(delegation));
                }

                return due is null ? Array.Empty<Nfs40DelegationRecallInfo>() : due;
            }
        }

        /// <summary>
        /// Records how a CB_RECALL ended. NFS4_OK means the client began returning the delegation (RFC 7530 Section
        /// 18.2.5); any other outcome leaves the recall to be retried until it is returned or revoked.
        /// </summary>
        /// <param name="tokenKey">The delegation.</param>
        /// <param name="acknowledged">True when the client answered NFS4_OK.</param>
        internal void CompleteRecallAttempt(string tokenKey, bool acknowledged)
        {
            lock (_syncRoot)
            {
                if (_delegationStatesByToken.TryGetValue(tokenKey, out DelegationStateRecord? delegation))
                {
                    delegation.RecallInFlight = false;
                    delegation.RecallAcknowledged |= acknowledged;
                }
            }
        }

        /// <summary>
        /// Revokes every recalled delegation not returned within the recall timeout (RFC 7530 Sections 10.2 and 10.4.6),
        /// measured from the recall or from the client's last RENEW that was answered NFS4ERR_CB_PATH_DOWN. The revoked stateids become NFS4ERR_BAD_STATEID (RFC 7530 Section 10.2.1).
        /// </summary>
        /// <returns>The revoked delegations.</returns>
        internal IReadOnlyList<Nfs40DelegationRecallInfo> RevokeOverdueRecalls()
        {
            DateTimeOffset now = GetUtcNow();
            TimeSpan timeout = _delegationSettings.GetEffectiveRecallTimeout(_leaseWindow);
            lock (_syncRoot)
            {
                List<DelegationStateRecord>? overdue = null;
                foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
                {
                    // RFC 7530 10.4.6: not while the client keeps renewing after RENEW answered NFS4ERR_CB_PATH_DOWN; it
                    // gets a further recall timeout from its last such RENEW to return the delegation.
                    DateTimeOffset? since = delegation.RecallRequestedUtc;
                    DateTimeOffset? renewed = delegation.Client.RenewedWithPathDownUtc;
                    if (since.HasValue && renewed.HasValue && renewed.Value > since.Value)
                    {
                        since = renewed;
                    }

                    if (delegation.RecallRequested
                        && since.HasValue
                        && now - since.Value >= timeout)
                    {
                        overdue ??= new List<DelegationStateRecord>();
                        overdue.Add(delegation);
                    }
                }

                if (overdue is null)
                {
                    return Array.Empty<Nfs40DelegationRecallInfo>();
                }

                List<Nfs40DelegationRecallInfo> revoked = new List<Nfs40DelegationRecallInfo>(overdue.Count);
                for (int index = 0; index < overdue.Count; index++)
                {
                    revoked.Add(new Nfs40DelegationRecallInfo(overdue[index]));
                    RemoveDelegationStateUnlocked(overdue[index].TokenKey);
                }

                return revoked;
            }
        }

        /// <summary>
        /// Returns whether any delegation is held through this listener (so the delegation timer has work).
        /// </summary>
        /// <returns>True when a delegation exists.</returns>
        internal bool HasDelegations()
        {
            lock (_syncRoot)
            {
                return _delegationStatesByToken.Count > 0;
            }
        }

        /// <summary>
        /// Returns a snapshot of the client's callback path, or null for an unknown or unconfirmed client.
        /// </summary>
        /// <param name="clientId">The client ID.</param>
        /// <returns>The snapshot.</returns>
        internal Nfs40CallbackTarget? GetCallbackTarget(ulong clientId)
        {
            lock (_syncRoot)
            {
                if (!_clientsById.TryGetValue(clientId, out ClientRecord? client) || !client.IsConfirmed)
                {
                    return null;
                }

                return new Nfs40CallbackTarget(
                    client.ClientId,
                    client.CallbackEpoch,
                    client.CallbackNetId,
                    client.CallbackAddress,
                    client.CallbackProgram,
                    client.CallbackIdent,
                    client.CallbackCredential,
                    client.CallbackRequiresGss,
                    client.CallbackState);
            }
        }

        /// <summary>
        /// Records the callback path state the delegation service observed for a client, ignoring a result for a callback
        /// the client has since replaced (an older <paramref name="epoch"/>).
        /// </summary>
        /// <param name="clientId">The client ID.</param>
        /// <param name="epoch">The callback epoch the result belongs to.</param>
        /// <param name="state">The observed state.</param>
        internal void SetCallbackState(ulong clientId, long epoch, Nfs40CallbackState state)
        {
            lock (_syncRoot)
            {
                if (_clientsById.TryGetValue(clientId, out ClientRecord? client) && client.CallbackEpoch == epoch)
                {
                    client.CallbackState = state;
                }
            }
        }

        /// <summary>
        /// Returns the confirmed clients whose callback path has not been probed since it was set, or was found down
        /// (RFC 7530 Section 10.4.5: the server probes a failed callback path periodically).
        /// </summary>
        /// <returns>The client IDs.</returns>
        internal IReadOnlyList<ulong> GetUnprobedClients()
        {
            lock (_syncRoot)
            {
                List<ulong>? clients = null;
                foreach (ClientRecord client in _clientsById.Values)
                {
                    if (client.IsConfirmed && client.CallbackState != Nfs40CallbackState.Up)
                    {
                        clients ??= new List<ulong>();
                        clients.Add(client.ClientId);
                    }
                }

                return clients is null ? Array.Empty<ulong>() : clients;
            }
        }

        /// <summary>
        /// Returns the keys of the files on which this listener holds delegations that match <paramref name="storeFileKey"/>,
        /// with every delegation on them marked for recall (an external change, <see cref="OpenNfsServer.RecallDelegationsAsync(NfsFileHandleTarget, NfsDelegationRecallReason, CancellationToken)"/>).
        /// </summary>
        /// <param name="storeFileKey">The state-store key of the file.</param>
        /// <param name="writeDelegationsOnly">True when the change is a read.</param>
        /// <returns>The outstanding delegations.</returns>
        internal IReadOnlyList<Nfs40DelegationRecallInfo> RequestExternalRecalls(string storeFileKey, bool writeDelegationsOnly)
        {
            return RequestConflictRecalls(storeFileKey, 0UL, writeDelegationsOnly);
        }

        /// <summary>
        /// Gets a value indicating whether any client of this listener has the file open, locked, or delegated in a way
        /// that a delegation of <paramref name="kind"/> granted to a client of another listener would conflict with.
        /// </summary>
        internal bool ConflictsWithForeignGrant(string fileKey, NfsDelegationKind kind)
        {
            lock (_syncRoot)
            {
                foreach (OpenStateRecord existing in _statesByToken.Values)
                {
                    if (NfsStateFileKeys.AreSame(existing.FileKey, fileKey)
                        && (kind == NfsDelegationKind.Write || Writes(existing.ShareAccess) || DeniesRead(existing.ShareDeny)))
                    {
                        return true;
                    }
                }

                if (kind == NfsDelegationKind.Write)
                {
                    foreach (LockStateRecord lockState in _lockStatesByToken.Values)
                    {
                        if (lockState.HasActiveLocks && NfsStateFileKeys.AreSame(lockState.FileKey, fileKey))
                        {
                            return true;
                        }
                    }
                }

                foreach (DelegationStateRecord existing in _delegationStatesByToken.Values)
                {
                    if (NfsStateFileKeys.AreSame(existing.FileKey, fileKey)
                        && (existing.RecallRequested || kind == NfsDelegationKind.Write || existing.Kind == NfsDelegationKind.Write))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private static NfsAuthSysCredential? GetCallbackCredential(out bool requiresGss)
        {
            // RFC 7530 3.3.3: the callback uses the security flavor of the SETCLIENTID; for AUTH_SYS the credential the
            // client used. RPCSEC_GSS callbacks need the server to act as a GSS initiator, which it does not, so a client
            // that set its callback over RPCSEC_GSS is never granted a delegation.
            NfsCallerContext? caller = NfsCallerContextScope.Current;
            requiresGss = caller is not null && caller.GssPrincipal is not null;
            return caller?.AuthSys;
        }

        private static void MarkRecallRequestedUnlocked(DelegationStateRecord delegation, DateTimeOffset now)
        {
            if (!delegation.RecallRequested)
            {
                delegation.RecallRequested = true;
                delegation.RecallRequestedUtc = now;
            }
        }

        private List<Nfs40DelegationRecallInfo>? CollectOpenConflictRecallsUnlocked(
            string fileKey,
            ulong requestingClientId,
            uint requestedAccess,
            uint requestedDeny,
            DateTimeOffset now)
        {
            List<Nfs40DelegationRecallInfo>? recalls = null;
            foreach (DelegationStateRecord delegation in _delegationStatesByToken.Values)
            {
                if (delegation.Client.ClientId == requestingClientId
                    || !NfsStateFileKeys.AreSame(delegation.FileKey, fileKey))
                {
                    continue;
                }

                // RFC 7530 10.4: a read delegation conflicts with an open for write or one that denies read; a write
                // delegation with any open by another client.
                bool conflicts = delegation.Kind == NfsDelegationKind.Write
                    || Writes(requestedAccess)
                    || DeniesRead(requestedDeny);
                if (!conflicts)
                {
                    continue;
                }

                MarkRecallRequestedUnlocked(delegation, now);
                recalls ??= new List<Nfs40DelegationRecallInfo>();
                recalls.Add(new Nfs40DelegationRecallInfo(delegation));
            }

            return recalls;
        }

        private bool CanGrantDelegationUnlocked(ClientRecord client, OpenStateRecord openState, NfsDelegationKind delegationKind)
        {
            // RFC 7530 10.2 and 10.4: never before the callback path has answered, and never past the limits.
            if (client.CallbackState != Nfs40CallbackState.Up
                || client.CallbackRequiresGss
                || _delegationStatesByToken.Count >= _delegationSettings.MaximumDelegations
                || client.DelegationStateKeys.Count >= _delegationSettings.MaximumDelegationsPerClient)
            {
                return false;
            }

            if (delegationKind == NfsDelegationKind.Read)
            {
                // A read delegation is offered for an open that does not write, while no other client has the file open
                // for write (it could change the data the delegation lets the client cache).
                if (!_delegationSettings.AllowReadDelegations || !Reads(openState.ShareAccess) || Writes(openState.ShareAccess))
                {
                    return false;
                }
            }
            else
            {
                // A write delegation lets the client handle every open itself: no other client may have the file open.
                if (!_delegationSettings.AllowWriteDelegations || !Writes(openState.ShareAccess))
                {
                    return false;
                }
            }

            foreach (OpenStateRecord existing in _statesByToken.Values)
            {
                if (existing.Owner.Client.ClientId == client.ClientId
                    || !NfsStateFileKeys.AreSame(existing.FileKey, openState.FileKey))
                {
                    continue;
                }

                if (delegationKind == NfsDelegationKind.Write || Writes(existing.ShareAccess) || DeniesRead(existing.ShareDeny))
                {
                    return false;
                }
            }

            if (delegationKind == NfsDelegationKind.Write)
            {
                foreach (LockStateRecord lockState in _lockStatesByToken.Values)
                {
                    if (lockState.HasActiveLocks
                        && lockState.Owner.Client.ClientId != client.ClientId
                        && NfsStateFileKeys.AreSame(lockState.FileKey, openState.FileKey))
                    {
                        return false;
                    }
                }
            }

            foreach (DelegationStateRecord existing in _delegationStatesByToken.Values)
            {
                // A file being recalled is not delegated again until the recall ends.
                if (NfsStateFileKeys.AreSame(existing.FileKey, openState.FileKey) && existing.RecallRequested)
                {
                    return false;
                }
            }

            return FindConflictingDelegationUnlocked(openState.FileKey, client.ClientId, delegationKind) is null;
        }

        private DelegationStateRecord? FindConflictingDelegationUnlocked(string fileKey, ulong clientId, NfsDelegationKind delegationKind)
        {
            foreach (DelegationStateRecord existing in _delegationStatesByToken.Values)
            {
                if (existing.Client.ClientId != clientId
                    && NfsStateFileKeys.AreSame(existing.FileKey, fileKey)
                    && (delegationKind == NfsDelegationKind.Write || existing.Kind == NfsDelegationKind.Write))
                {
                    return existing;
                }
            }

            return null;
        }

        private DelegationStateRecord? FindClientDelegationUnlocked(ClientRecord client, string fileKey)
        {
            foreach (string tokenKey in client.DelegationStateKeys)
            {
                if (_delegationStatesByToken.TryGetValue(tokenKey, out DelegationStateRecord? delegation)
                    && NfsStateFileKeys.AreSame(delegation.FileKey, fileKey))
                {
                    return delegation;
                }
            }

            return null;
        }

        /// <summary>
        /// READ or WRITE with a delegation stateid (RFC 7530 Section 10.2: the delegation stateid may be used by every
        /// open-owner of the client): a read delegation allows READ, a write delegation READ and WRITE.
        /// </summary>
        private nfsstat4 ValidateDelegationIoUnlocked(stateid4? stateId, string fileKey, bool write, DateTimeOffset now)
        {
            nfsstat4 status = LookupDelegationStateUnlocked(stateId, now, out DelegationStateRecord? delegation, fileKey);
            if (status != nfsstat4.NFS4_OK || delegation is null)
            {
                return status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : status;
            }

            if (write && delegation.Kind != NfsDelegationKind.Write)
            {
                return nfsstat4.NFS4ERR_OPENMODE;
            }

            delegation.Client.LastRenewUtc = now;
            foreach (OpenStateRecord existing in _statesByToken.Values)
            {
                if (existing.Owner.Client.ClientId == delegation.Client.ClientId
                    || !NfsStateFileKeys.AreSame(existing.FileKey, fileKey))
                {
                    continue;
                }

                if (write ? DeniesWrite(existing.ShareDeny) : DeniesRead(existing.ShareDeny))
                {
                    return nfsstat4.NFS4ERR_LOCKED;
                }
            }

            return nfsstat4.NFS4_OK;
        }

        private nfsstat4 LookupDelegationStateUnlocked(
            stateid4? stateId,
            DateTimeOffset now,
            out DelegationStateRecord? stateRecord,
            string? fileKey = null)
        {
            stateRecord = null;
            nfsstat4 otherStatus = CheckStateIdOtherUnlocked(stateId, out string tokenKey);
            if (otherStatus != nfsstat4.NFS4_OK)
            {
                return otherStatus;
            }

            if (!_delegationStatesByToken.TryGetValue(tokenKey, out stateRecord))
            {
                return UnknownStateTokenStatusUnlocked(tokenKey);
            }

            if (!BytesEqual(stateRecord.Token, stateId!.other!)
                || (fileKey is not null && !NfsStateFileKeys.AreSame(stateRecord.FileKey, fileKey)))
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            ClientRecord client = stateRecord.Client;
            if (IsExpiredUnlocked(client, now))
            {
                RemoveClientUnlocked(client);
                stateRecord = null;
                return nfsstat4.NFS4ERR_EXPIRED;
            }

            if (!client.IsConfirmed)
            {
                stateRecord = null;
                return nfsstat4.NFS4ERR_STALE_CLIENTID;
            }

            nfsstat4 sequenceStatus = CompareStateSequenceId(stateId.seqid, stateRecord.StateSequenceId);
            if (sequenceStatus != nfsstat4.NFS4_OK)
            {
                stateRecord = null;
                return sequenceStatus;
            }

            return nfsstat4.NFS4_OK;
        }

        private void RemoveDelegationStateUnlocked(string stateKey)
        {
            if (!_delegationStatesByToken.TryGetValue(stateKey, out DelegationStateRecord? delegation))
            {
                return;
            }

            _delegationStatesByToken.Remove(stateKey);
            delegation.Client.DelegationStateKeys.Remove(stateKey);
            string delegationKey = CreateDelegationStoreKey(stateKey);
            EnqueueStoreWorkUnlocked(token => _store.RemoveDelegationAsync(delegationKey, token));
        }

        private async Task<IReadOnlyList<Nfs40DelegationRecallInfo>> CollectRemoteRecallRequestsAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            lock (_syncRoot)
            {
                if (_delegationStatesByToken.Count == 0)
                {
                    return Array.Empty<Nfs40DelegationRecallInfo>();
                }
            }

            IReadOnlyList<NfsStateDelegation> requests =
                await _store.GetRecallRequestsAsync(_instanceId, cancellationToken).ConfigureAwait(false);
            if (requests.Count == 0)
            {
                return Array.Empty<Nfs40DelegationRecallInfo>();
            }

            string prefix = CreateDelegationStoreKey(string.Empty);
            List<Nfs40DelegationRecallInfo> recalls = new List<Nfs40DelegationRecallInfo>();
            lock (_syncRoot)
            {
                for (int index = 0; index < requests.Count; index++)
                {
                    string key = requests[index].DelegationKey;
                    if (!key.StartsWith(prefix, StringComparison.Ordinal)
                        || !_delegationStatesByToken.TryGetValue(key.Substring(prefix.Length), out DelegationStateRecord? delegation)
                        || delegation.RecallRequested)
                    {
                        continue;
                    }

                    MarkRecallRequestedUnlocked(delegation, now);
                    recalls.Add(new Nfs40DelegationRecallInfo(delegation));
                }
            }

            return recalls;
        }
    }
}
