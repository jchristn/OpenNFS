namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.State;

    /// <summary>
    /// Open delegations of NFSv4.1 and NFSv4.2 clients (RFC 8881 Sections 10.2 to 10.4): grant, return, conflicts,
    /// recall bookkeeping, and revocation with SEQ4_STATUS_RECALLABLE_STATE_REVOKED.
    /// </summary>
    internal sealed partial class Nfs41StateManager
    {
        private readonly Dictionary<string, List<Nfs41DelegationStateRecord>> _DelegationsByFile = new Dictionary<string, List<Nfs41DelegationStateRecord>>(StringComparer.Ordinal);
        private NfsDelegationSettings _DelegationSettings = new NfsDelegationSettings();
        private int _DelegationCount;

        /// <summary>
        /// Gets or sets the delegation settings of the listener.
        /// </summary>
        internal NfsDelegationSettings DelegationSettings
        {
            get => _DelegationSettings;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _DelegationSettings = value;
            }
        }

        /// <summary>
        /// Gets the number of delegations in force (not revoked).
        /// </summary>
        internal int DelegationCount
        {
            get
            {
                lock (_Gate)
                {
                    return _DelegationCount;
                }
            }
        }

        /// <summary>
        /// Grants a delegation on <paramref name="file"/> to <paramref name="client"/> when nothing conflicts (RFC 8881
        /// Section 10.4): a backchannel that answered, no conflicting open, lock, or delegation of another client, the
        /// limits, and the state store. A reclaim (CLAIM_PREVIOUS with a delegation type, RFC 8881 Section 10.2.1) is
        /// granted regardless, with recall set while the backchannel is unproven.
        /// </summary>
        internal async Task<Nfs41DelegationDecision> TryGrantDelegationAsync(
            Nfs41ClientRecord client,
            Nfs41ResolvedHandle file,
            NfsDelegationKind kind,
            ulong change,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(file);
            Nfs41DelegationStateRecord record;
            bool recallAtGrant = false;
            lock (_Gate)
            {
                Nfs41DelegationStateRecord? existing = FindClientDelegationUnlocked(client, file.FileKey);
                if (existing is not null)
                {
                    // RFC 8881 18.16.3: atomic upgrade and downgrade are not supported.
                    if (existing.DelegationKind == kind)
                    {
                        return reclaim ? Nfs41DelegationDecision.Granted(existing) : Nfs41DelegationDecision.None(why_no_delegation4.WND4_CONTENTION);
                    }

                    return Nfs41DelegationDecision.None(kind == NfsDelegationKind.Write ? why_no_delegation4.WND4_NOT_SUPP_UPGRADE : why_no_delegation4.WND4_NOT_SUPP_DOWNGRADE);
                }

                if (reclaim)
                {
                    recallAtGrant = !HasUsableBackchannelUnlocked(client);
                }
                else
                {
                    if (!HasUsableBackchannelUnlocked(client)
                        || _DelegationCount >= _DelegationSettings.MaximumDelegations
                        || CountClientDelegationsUnlocked(client) >= _DelegationSettings.MaximumDelegationsPerClient)
                    {
                        return Nfs41DelegationDecision.None(why_no_delegation4.WND4_RESOURCE);
                    }

                    if (ConflictsWithGrantUnlocked(client, file.FileKey, kind))
                    {
                        return Nfs41DelegationDecision.None(why_no_delegation4.WND4_CONTENTION);
                    }
                }

                record = new Nfs41DelegationStateRecord(AllocateOtherUnlocked(), client, file, kind, change, _UtcNow());
                if (recallAtGrant)
                {
                    record.RecallRequested = true;
                    record.RecallRequestedUtc = _UtcNow();
                    record.RecallAcknowledged = true;
                }

                client.States[record.OtherKey] = record;
                AttachDelegationUnlocked(record);
            }

            // Cross-instance conflicts are decided by the state store (another node's opens or delegations).
            string storeKey = _Bridge.InstanceId + "|delegation41|" + record.OtherKey;
            string? clientKey = client.StoreKey;
            bool recorded = clientKey is null || await _Bridge.Store.TryAddDelegationAsync(
                new NfsStateDelegation(storeKey, record.StoreFileKey, clientKey, _Bridge.InstanceId, kind),
                _UtcNow(),
                cancellationToken).ConfigureAwait(false);
            lock (_Gate)
            {
                if (clientKey is not null && recorded)
                {
                    record.StoreKey = storeKey;
                }

                if (!recorded && !reclaim)
                {
                    RemoveDelegationUnlocked(record);
                    return Nfs41DelegationDecision.None(why_no_delegation4.WND4_CONTENTION);
                }

                if (!recorded)
                {
                    record.RecallRequested = true;
                    record.RecallRequestedUtc ??= _UtcNow();
                }

                if (!client.States.ContainsKey(record.OtherKey))
                {
                    return Nfs41DelegationDecision.None(why_no_delegation4.WND4_CONTENTION);
                }

                return Nfs41DelegationDecision.Granted(record);
            }
        }

        /// <summary>
        /// DELEGRETURN (RFC 8881 Section 18.6): ends the delegation the stateid names on the current file.
        /// </summary>
        internal nfsstat4 ReturnDelegation(Nfs41ClientRecord client, stateid4 stateId, string fileKey, out Nfs41DelegationStateRecord? returned)
        {
            returned = null;
            Nfs41StateLookup lookup = ResolveStateId(client, stateId, fileKey, false, false, false, true);
            if (lookup.State is Nfs41DelegationStateRecord revoked && revoked.IsRevoked)
            {
                // RFC 8881 18.6.3: returning a revoked delegation is NFS4ERR_DELEG_REVOKED; the client frees it with
                // FREE_STATEID.
                return nfsstat4.NFS4ERR_DELEG_REVOKED;
            }

            if (lookup.Status != nfsstat4.NFS4_OK || lookup.State is not Nfs41DelegationStateRecord delegation)
            {
                return lookup.Status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : lookup.Status;
            }

            lock (_Gate)
            {
                RemoveDelegationUnlocked(delegation);
                returned = delegation;
                return nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// Looks up a delegation of the client on the file (CLAIM_DELEG_CUR_FH, CLAIM_DELEGATE_CUR, RFC 8881 Section
        /// 18.16.3): the stateid must name a delegation in force of this client and this file.
        /// </summary>
        internal nfsstat4 ValidateDelegateCurrentClaim(Nfs41ClientRecord client, stateid4? stateId, string fileKey)
        {
            if (stateId is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            Nfs41StateLookup lookup = ResolveStateId(client, stateId, fileKey, false, false, false, true);
            if (lookup.Status != nfsstat4.NFS4_OK)
            {
                return lookup.Status;
            }

            return lookup.State is Nfs41DelegationStateRecord ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_BAD_STATEID;
        }

        /// <summary>
        /// Returns the delegations of other clients an OPEN with this access and deny conflicts with (RFC 8881 Sections
        /// 10.4 and 18.16.4), marking each for recall.
        /// </summary>
        internal IReadOnlyList<Nfs41DelegationStateRecord> CollectOpenConflicts(Nfs41ClientRecord client, string fileKey, uint access, uint deny)
        {
            lock (_Gate)
            {
                List<Nfs41DelegationStateRecord>? recalls = null;
                if (!_DelegationsByFile.TryGetValue(fileKey, out List<Nfs41DelegationStateRecord>? delegations))
                {
                    return Array.Empty<Nfs41DelegationStateRecord>();
                }

                for (int index = 0; index < delegations.Count; index++)
                {
                    Nfs41DelegationStateRecord delegation = delegations[index];
                    if (delegation.Client.ClientId == client.ClientId)
                    {
                        continue;
                    }

                    // RFC 8881 18.16.4: any open by another client conflicts with a write delegation; an open for write or
                    // denying read with a read delegation.
                    bool conflicts = delegation.DelegationKind == NfsDelegationKind.Write
                        || (access & (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE) != 0U
                        || (deny & (uint)Nfs41Constants.OPEN4_SHARE_DENY_READ) != 0U;
                    if (conflicts)
                    {
                        MarkRecallUnlocked(delegation);
                        recalls ??= new List<Nfs41DelegationStateRecord>();
                        recalls.Add(delegation);
                    }
                }

                return recalls is null ? Array.Empty<Nfs41DelegationStateRecord>() : recalls;
            }
        }

        /// <summary>
        /// Returns the delegations of clients other than <paramref name="requester"/> that an operation conflicts with
        /// (RFC 8881 Section 10.4.4: WRITE or READ with a special stateid, SETATTR, REMOVE, RENAME, LINK), marking each for
        /// recall.
        /// </summary>
        internal IReadOnlyList<Nfs41DelegationStateRecord> CollectConflicts(ulong requester, string fileKey, bool writeDelegationsOnly)
        {
            lock (_Gate)
            {
                List<Nfs41DelegationStateRecord>? recalls = null;
                if (!_DelegationsByFile.TryGetValue(fileKey, out List<Nfs41DelegationStateRecord>? delegations))
                {
                    return Array.Empty<Nfs41DelegationStateRecord>();
                }

                for (int index = 0; index < delegations.Count; index++)
                {
                    Nfs41DelegationStateRecord delegation = delegations[index];
                    if ((requester != 0UL && delegation.Client.ClientId == requester)
                        || (writeDelegationsOnly && delegation.DelegationKind != NfsDelegationKind.Write))
                    {
                        continue;
                    }

                    MarkRecallUnlocked(delegation);
                    recalls ??= new List<Nfs41DelegationStateRecord>();
                    recalls.Add(delegation);
                }

                return recalls is null ? Array.Empty<Nfs41DelegationStateRecord>() : recalls;
            }
        }

        /// <summary>
        /// Returns the write delegation a client other than <paramref name="requester"/> holds on the file, or null.
        /// </summary>
        internal Nfs41DelegationStateRecord? FindForeignWriteDelegation(ulong requester, string fileKey)
        {
            lock (_Gate)
            {
                if (_DelegationsByFile.TryGetValue(fileKey, out List<Nfs41DelegationStateRecord>? delegations))
                {
                    for (int index = 0; index < delegations.Count; index++)
                    {
                        if (delegations[index].DelegationKind == NfsDelegationKind.Write && delegations[index].Client.ClientId != requester)
                        {
                            return delegations[index];
                        }
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// Takes the CB_GETATTR of a write delegation to send, unless one is in flight.
        /// </summary>
        internal bool TryBeginCallbackAttributes(Nfs41DelegationStateRecord delegation)
        {
            lock (_Gate)
            {
                if (delegation.CallbackAttributesInFlight || delegation.IsRevoked)
                {
                    return false;
                }

                delegation.CallbackAttributesInFlight = true;
                return true;
            }
        }

        /// <summary>
        /// Records a CB_GETATTR answer (RFC 8881 Section 10.4.3), or a failure (both values null).
        /// </summary>
        internal void CompleteCallbackAttributes(Nfs41DelegationStateRecord delegation, ulong? change, ulong? size, bool answered)
        {
            lock (_Gate)
            {
                delegation.CallbackAttributesInFlight = false;
                if (answered)
                {
                    delegation.CallbackChange = change;
                    delegation.CallbackSize = size;
                    delegation.CallbackAttributesUtc = _UtcNow();
                }
            }
        }

        /// <summary>
        /// Applies the RFC 8881 Section 10.4.3 algorithm to a recent CB_GETATTR answer. Returns true with the size and the
        /// change value (nsc) to report when the file is modified at the client; false when the server's own attributes
        /// stand.
        /// </summary>
        internal bool TryGetModifiedAttributes(Nfs41DelegationStateRecord delegation, ulong serverSize, ulong serverChange, TimeSpan freshness, out ulong size, out ulong change)
        {
            size = serverSize;
            change = serverChange;
            lock (_Gate)
            {
                if (!delegation.CallbackAttributesUtc.HasValue || _UtcNow() - delegation.CallbackAttributesUtc.Value > freshness)
                {
                    return false;
                }

                // modified becomes TRUE the first time cc != sc, and stays TRUE until the delegation ends.
                if (!delegation.Modified && delegation.CallbackChange.HasValue && delegation.CallbackChange.Value != delegation.GrantChange)
                {
                    delegation.Modified = true;
                }

                if (!delegation.Modified)
                {
                    return false;
                }

                // nsc >= sc + 1, and greater than every nsc returned before.
                ulong previous = Math.Max(delegation.ReportedChange, serverChange);
                delegation.ReportedChange = previous == ulong.MaxValue ? previous : previous + 1UL;
                size = delegation.CallbackSize ?? serverSize;
                change = delegation.ReportedChange;
                return true;
            }
        }

        /// <summary>
        /// Returns whether the delegation's CB_GETATTR answer is recent enough to use.
        /// </summary>
        internal bool HasFreshCallbackAttributes(Nfs41DelegationStateRecord delegation, TimeSpan freshness)
        {
            lock (_Gate)
            {
                return delegation.CallbackAttributesUtc.HasValue && _UtcNow() - delegation.CallbackAttributesUtc.Value <= freshness;
            }
        }

        /// <summary>
        /// Takes the delegations whose CB_RECALL is due, marking each in flight.
        /// </summary>
        internal IReadOnlyList<Nfs41DelegationStateRecord> TakeDueRecalls(TimeSpan retryInterval)
        {
            lock (_Gate)
            {
                DateTimeOffset now = _UtcNow();
                List<Nfs41DelegationStateRecord>? due = null;
                foreach (List<Nfs41DelegationStateRecord> delegations in _DelegationsByFile.Values)
                {
                    for (int index = 0; index < delegations.Count; index++)
                    {
                        Nfs41DelegationStateRecord delegation = delegations[index];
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
                        due ??= new List<Nfs41DelegationStateRecord>();
                        due.Add(delegation);
                    }
                }

                return due is null ? Array.Empty<Nfs41DelegationStateRecord>() : due;
            }
        }

        /// <summary>
        /// Records how a CB_RECALL ended.
        /// </summary>
        internal void CompleteRecallAttempt(Nfs41DelegationStateRecord delegation, bool acknowledged)
        {
            lock (_Gate)
            {
                delegation.RecallInFlight = false;
                delegation.RecallAcknowledged |= acknowledged;
            }
        }

        /// <summary>
        /// Revokes every recalled delegation not returned within the recall timeout (RFC 8881 Section 10.4.5 and 10.2.1:
        /// not sooner than one lease period after the recall). The stateid then answers NFS4ERR_DELEG_REVOKED and SEQUENCE
        /// reports SEQ4_STATUS_RECALLABLE_STATE_REVOKED until the client frees it with FREE_STATEID.
        /// </summary>
        internal IReadOnlyList<Nfs41DelegationStateRecord> RevokeOverdueRecalls()
        {
            TimeSpan timeout = _DelegationSettings.GetEffectiveRecallTimeout(_Options.LeaseTime);
            lock (_Gate)
            {
                DateTimeOffset now = _UtcNow();
                List<Nfs41DelegationStateRecord>? overdue = null;
                foreach (List<Nfs41DelegationStateRecord> delegations in _DelegationsByFile.Values)
                {
                    for (int index = 0; index < delegations.Count; index++)
                    {
                        Nfs41DelegationStateRecord delegation = delegations[index];
                        if (delegation.RecallRequested && delegation.RecallRequestedUtc.HasValue && now - delegation.RecallRequestedUtc.Value >= timeout)
                        {
                            overdue ??= new List<Nfs41DelegationStateRecord>();
                            overdue.Add(delegation);
                        }
                    }
                }

                if (overdue is null)
                {
                    return Array.Empty<Nfs41DelegationStateRecord>();
                }

                for (int index = 0; index < overdue.Count; index++)
                {
                    RevokeDelegationUnlocked(overdue[index]);
                }

                return overdue;
            }
        }

        /// <summary>
        /// Revokes every delegation of the client (CB_RECALL_ANY not honored, or the backchannel unusable through a lease).
        /// </summary>
        internal void RevokeDelegation(Nfs41DelegationStateRecord delegation)
        {
            lock (_Gate)
            {
                if (!delegation.IsRevoked && IsHeldUnlocked(delegation))
                {
                    RevokeDelegationUnlocked(delegation);
                }
            }
        }

        /// <summary>
        /// Returns whether any delegation is in force.
        /// </summary>
        internal bool HasDelegations()
        {
            lock (_Gate)
            {
                return _DelegationCount > 0;
            }
        }

        /// <summary>
        /// Returns the sessions whose backchannel is bound but not yet proven.
        /// </summary>
        internal IReadOnlyList<Nfs41SessionRecord> GetUnprobedBackchannels()
        {
            lock (_Gate)
            {
                List<Nfs41SessionRecord>? sessions = null;
                foreach (Nfs41SessionRecord session in _Sessions.Values)
                {
                    if (session.BackConnections.Count > 0 && session.BackchannelState != Nfs41BackchannelState.Up)
                    {
                        sessions ??= new List<Nfs41SessionRecord>();
                        sessions.Add(session);
                    }
                }

                return sessions is null ? Array.Empty<Nfs41SessionRecord>() : sessions;
            }
        }

        /// <summary>
        /// Returns the backchannel connections of a client's sessions, the session with a proven backchannel first.
        /// </summary>
        internal IReadOnlyList<Nfs41BackchannelRoute> GetBackchannelRoutes(Nfs41ClientRecord client)
        {
            lock (_Gate)
            {
                List<Nfs41BackchannelRoute> routes = new List<Nfs41BackchannelRoute>();
                foreach (Nfs41SessionRecord session in client.Sessions.Values)
                {
                    foreach (string connection in session.BackConnections)
                    {
                        routes.Add(new Nfs41BackchannelRoute(session, connection));
                    }
                }

                routes.Sort(static (left, right) => (right.Session.BackchannelState == Nfs41BackchannelState.Up ? 1 : 0) - (left.Session.BackchannelState == Nfs41BackchannelState.Up ? 1 : 0));
                return routes;
            }
        }

        /// <summary>
        /// Records the minor version a session was created with.
        /// </summary>
        internal void SetSessionMinorVersion(byte[] sessionId, uint minorVersion)
        {
            lock (_Gate)
            {
                if (_Sessions.TryGetValue(Convert.ToHexString(sessionId), out Nfs41SessionRecord? session))
                {
                    session.MinorVersion = minorVersion;
                }
            }
        }

        /// <summary>
        /// Records the backchannel state of a session.
        /// </summary>
        internal void SetBackchannelState(Nfs41SessionRecord session, Nfs41BackchannelState state)
        {
            lock (_Gate)
            {
                session.BackchannelState = state;
            }
        }

        /// <summary>
        /// Reads the recall requests other instances left in the state store for delegations granted here (RFC 8881
        /// Section 10.2), marking each for recall.
        /// </summary>
        internal async Task<IReadOnlyList<Nfs41DelegationStateRecord>> CollectRemoteRecallRequestsAsync(CancellationToken cancellationToken)
        {
            if (!HasDelegations())
            {
                return Array.Empty<Nfs41DelegationStateRecord>();
            }

            IReadOnlyList<NfsStateDelegation> requests = await _Bridge.Store.GetRecallRequestsAsync(_Bridge.InstanceId, cancellationToken).ConfigureAwait(false);
            if (requests.Count == 0)
            {
                return Array.Empty<Nfs41DelegationStateRecord>();
            }

            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < requests.Count; index++)
            {
                keys.Add(requests[index].DelegationKey);
            }

            List<Nfs41DelegationStateRecord> recalls = new List<Nfs41DelegationStateRecord>();
            lock (_Gate)
            {
                foreach (List<Nfs41DelegationStateRecord> delegations in _DelegationsByFile.Values)
                {
                    for (int index = 0; index < delegations.Count; index++)
                    {
                        Nfs41DelegationStateRecord delegation = delegations[index];
                        if (delegation.StoreKey is not null && keys.Contains(delegation.StoreKey) && !delegation.RecallRequested)
                        {
                            MarkRecallUnlocked(delegation);
                            recalls.Add(delegation);
                        }
                    }
                }
            }

            return recalls;
        }

        /// <summary>
        /// Returns the delegations of a client, for CB_RECALL_ANY (RFC 8881 Section 20.6).
        /// </summary>
        internal IReadOnlyList<Nfs41DelegationStateRecord> GetClientDelegations(Nfs41ClientRecord client)
        {
            lock (_Gate)
            {
                List<Nfs41DelegationStateRecord> delegations = new List<Nfs41DelegationStateRecord>();
                foreach (Nfs41StateRecord state in client.States.Values)
                {
                    if (state is Nfs41DelegationStateRecord delegation && !delegation.IsRevoked)
                    {
                        delegations.Add(delegation);
                    }
                }

                return delegations;
            }
        }

        private void MarkRecallUnlocked(Nfs41DelegationStateRecord delegation)
        {
            if (!delegation.RecallRequested)
            {
                delegation.RecallRequested = true;
                delegation.RecallRequestedUtc = _UtcNow();
            }
        }

        private static bool IsHeldUnlocked(Nfs41DelegationStateRecord delegation)
        {
            return delegation.Client.States.ContainsKey(delegation.OtherKey);
        }

        private bool HasUsableBackchannelUnlocked(Nfs41ClientRecord client)
        {
            foreach (Nfs41SessionRecord session in client.Sessions.Values)
            {
                if (session.BackConnections.Count > 0 && session.BackchannelState == Nfs41BackchannelState.Up && session.CallbackSecurityUsable)
                {
                    return true;
                }
            }

            return false;
        }

        private int CountClientDelegationsUnlocked(Nfs41ClientRecord client)
        {
            int count = 0;
            foreach (Nfs41StateRecord state in client.States.Values)
            {
                if (state is Nfs41DelegationStateRecord delegation && !delegation.IsRevoked)
                {
                    count++;
                }
            }

            return count;
        }

        private Nfs41DelegationStateRecord? FindClientDelegationUnlocked(Nfs41ClientRecord client, string fileKey)
        {
            if (_DelegationsByFile.TryGetValue(fileKey, out List<Nfs41DelegationStateRecord>? delegations))
            {
                for (int index = 0; index < delegations.Count; index++)
                {
                    if (delegations[index].Client.ClientId == client.ClientId)
                    {
                        return delegations[index];
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Gets a value indicating whether any client of this listener holds an open, lock, or delegation on the file that
        /// a delegation of <paramref name="kind"/> for a client of another listener would conflict with.
        /// </summary>
        internal bool ConflictsWithForeignGrant(string fileKey, NfsDelegationKind kind)
        {
            lock (_Gate)
            {
                return ConflictsWithGrantUnlocked(0UL, fileKey, kind);
            }
        }

        private bool ConflictsWithGrantUnlocked(Nfs41ClientRecord client, string fileKey, NfsDelegationKind kind)
        {
            return ConflictsWithGrantUnlocked(client.ClientId, fileKey, kind);
        }

        private bool ConflictsWithGrantUnlocked(ulong clientId, string fileKey, NfsDelegationKind kind)
        {
            if (_OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? opens))
            {
                for (int index = 0; index < opens.Count; index++)
                {
                    Nfs41OpenStateRecord open = opens[index];
                    if (open.Client.ClientId == clientId)
                    {
                        continue;
                    }

                    if (kind == NfsDelegationKind.Write
                        || (open.ShareAccess & (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE) != 0U
                        || (open.ShareDeny & (uint)Nfs41Constants.OPEN4_SHARE_DENY_READ) != 0U)
                    {
                        return true;
                    }
                }
            }

            if (kind == NfsDelegationKind.Write && _LocksByFile.TryGetValue(fileKey, out List<Nfs41LockStateRecord>? locks))
            {
                for (int index = 0; index < locks.Count; index++)
                {
                    if (locks[index].Client.ClientId != clientId && locks[index].Locks.Count > 0)
                    {
                        return true;
                    }
                }
            }

            if (_DelegationsByFile.TryGetValue(fileKey, out List<Nfs41DelegationStateRecord>? delegations))
            {
                for (int index = 0; index < delegations.Count; index++)
                {
                    Nfs41DelegationStateRecord other = delegations[index];
                    if (other.RecallRequested
                        || (other.Client.ClientId != clientId && (kind == NfsDelegationKind.Write || other.DelegationKind == NfsDelegationKind.Write)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void AttachDelegationUnlocked(Nfs41DelegationStateRecord delegation)
        {
            if (!_DelegationsByFile.TryGetValue(delegation.FileKey, out List<Nfs41DelegationStateRecord>? delegations))
            {
                delegations = new List<Nfs41DelegationStateRecord>();
                _DelegationsByFile.Add(delegation.FileKey, delegations);
            }

            delegations.Add(delegation);
            _DelegationCount++;
        }

        private void DetachDelegationUnlocked(Nfs41DelegationStateRecord delegation)
        {
            if (_DelegationsByFile.TryGetValue(delegation.FileKey, out List<Nfs41DelegationStateRecord>? delegations)
                && delegations.Remove(delegation))
            {
                _DelegationCount--;
                if (delegations.Count == 0)
                {
                    _DelegationsByFile.Remove(delegation.FileKey);
                }
            }

            string? storeKey = delegation.StoreKey;
            if (storeKey is not null)
            {
                delegation.StoreKey = null;
                _Bridge.Enqueue(token => _Bridge.Store.RemoveDelegationAsync(storeKey, token));
            }
        }

        private void RemoveDelegationUnlocked(Nfs41DelegationStateRecord delegation)
        {
            DetachDelegationUnlocked(delegation);
            delegation.Client.States.Remove(delegation.OtherKey);
        }

        private void RevokeDelegationUnlocked(Nfs41DelegationStateRecord delegation)
        {
            DetachDelegationUnlocked(delegation);
            delegation.RevokedStatus = nfsstat4.NFS4ERR_DELEG_REVOKED;
            delegation.Client.RevocationFlags |= (uint)Nfs41Constants.SEQ4_STATUS_RECALLABLE_STATE_REVOKED;
        }
    }
}
