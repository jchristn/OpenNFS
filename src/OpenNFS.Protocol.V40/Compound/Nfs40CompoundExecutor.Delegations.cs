namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Callbacks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.State;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    /// <summary>
    /// The delegation side of the NFSv4.0 COMPOUND executor (RFC 7530 Sections 10.2 to 10.4): grants at OPEN, recalls on
    /// conflicting operations, and CB_GETATTR for GETATTR of a file another client holds a write delegation for.
    /// </summary>
    internal sealed partial class Nfs40CompoundExecutor
    {
        private readonly ConcurrentDictionary<string, ulong> _ClientsByConnection = new ConcurrentDictionary<string, ulong>(StringComparer.Ordinal);

        /// <summary>
        /// Gets the delegation service of this executor.
        /// </summary>
        internal Nfs40DelegationService Delegations => _delegations;

        /// <summary>
        /// Recalls the delegations of other clients that an operation on <paramref name="fileKey"/> conflicts with (RFC
        /// 7530 Sections 10.4.1 and 10.4.4) and, for a change the state store cannot attribute to an open of this
        /// instance, asks the store to recall those of other instances. Returns true when any conflicting delegation is
        /// outstanding, so the caller answers NFS4ERR_DELAY.
        /// </summary>
        /// <param name="fileKey">The key of the file.</param>
        /// <param name="target">The file, for the delegations other listeners of this server hold on it.</param>
        /// <param name="stateId">The stateid of the operation, or null for an operation without one (REMOVE, RENAME, LINK).</param>
        /// <param name="readOnly">True for a READ, which conflicts only with write delegations.</param>
        /// <param name="reason">Why the delegations are recalled.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the operation must wait.</returns>
        private async Task<bool> RecallConflictingDelegationsAsync(
            string fileKey,
            NfsFileHandleTarget target,
            stateid4? stateId,
            bool readOnly,
            NfsDelegationRecallReason reason,
            CancellationToken cancellationToken)
        {
            if (!_delegations.Enabled)
            {
                return false;
            }

            ulong requester = _stateManager.GetStateIdClient(stateId);
            IReadOnlyList<Nfs40DelegationRecallInfo> recalls = _stateManager.RequestConflictRecalls(fileKey, requester, readOnly);
            bool outstanding = recalls.Count > 0;
            if (outstanding)
            {
                await _delegations.StartRecallsAsync(recalls, reason, cancellationToken).ConfigureAwait(false);
            }

            // Every client of another listener of this server is another client here.
            outstanding |= await RecallOtherListenersAsync(target, readOnly, reason, cancellationToken).ConfigureAwait(false);

            if (requester == 0UL)
            {
                // A special stateid or no stateid: the store has not seen an open for this access, so delegations granted
                // through other instances are recalled as well (RFC 8881 Section 10.2).
                IReadOnlyList<NfsStateDelegation> remote = await _stateManager.Store.RequestDelegationRecallAsync(
                    fileKey,
                    _stateManager.InstanceId,
                    readOnly ? NfsStateIoKind.Read : NfsStateIoKind.Write,
                    DateTimeOffset.UtcNow,
                    cancellationToken).ConfigureAwait(false);
                outstanding |= remote.Count > 0;
            }

            return outstanding;
        }

        /// <summary>
        /// Recalls the conflicting delegations that the other NFSv4 listeners of this server (NFSv4.1, NFSv4.2) hold on the
        /// file. Returns true when any is outstanding.
        /// </summary>
        private async Task<bool> RecallOtherListenersAsync(NfsFileHandleTarget target, bool writeDelegationsOnly, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            return _delegations.Enabled
                && await _server.RecallOtherListenersAsync(_delegations, target, writeDelegationsOnly, reason, cancellationToken).ConfigureAwait(false) > 0;
        }

        /// <summary>
        /// Recalls the delegations held on a directory entry that is about to be removed, renamed, or replaced (RFC 7530
        /// Section 10.4.4). Only regular files carry delegations.
        /// </summary>
        private Task<bool> RecallForEntryAsync(string exportPath, NfsPathInfo childPathInfo, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            if (!_delegations.Enabled || !childPathInfo.Exists || childPathInfo.Kind != NfsPathKind.File)
            {
                return Task.FromResult(false);
            }

            NfsFileHandleTarget target = new NfsFileHandleTarget(exportPath, childPathInfo.Path, childPathInfo.Identity);
            string fileKey = Nfs40CompoundFileKeySupport.BuildOpenFileKey(_server.Settings.UsesOpaqueIdentity, target, childPathInfo);
            return RecallConflictingDelegationsAsync(fileKey, target, null, false, reason, cancellationToken);
        }

        /// <summary>
        /// Decides whether to offer a delegation with a successful OPEN and grants it (RFC 7530 Section 10.4): a write
        /// delegation for an open with write access, a read delegation otherwise, a regular file only, and only when the
        /// host (when it registered <see cref="Server.Abstractions.Capabilities.INfsDelegations"/>) agrees.
        /// </summary>
        private async Task<open_delegation4> TryGrantOpenDelegationAsync(
            OPEN4args arguments,
            stateid4? openStateId,
            Nfs40CompoundResolvedHandle openedHandle,
            open_delegation_type4 reclaimType,
            CancellationToken cancellationToken)
        {
            bool reclaim = reclaimType != open_delegation_type4.OPEN_DELEGATE_NONE;
            if ((!reclaim && !_delegations.Enabled) || openedHandle.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateNoDelegation();
            }

            NfsDelegationKind kind;
            if (reclaim)
            {
                kind = reclaimType == open_delegation_type4.OPEN_DELEGATE_WRITE ? NfsDelegationKind.Write : NfsDelegationKind.Read;
            }
            else
            {
                kind = Nfs40StateManager.Writes(arguments.share_access) ? NfsDelegationKind.Write : NfsDelegationKind.Read;
                if (_server.Capabilities.Delegations is not null)
                {
                    NfsAcquireDelegationResponse decision =
                        await _server.Capabilities.TrackedDelegations!.AcquireDelegationAsync(
                            new NfsAcquireDelegationRequest(
                                openedHandle.Target.ExportPath,
                                openedHandle.Target.SourcePath,
                                openedHandle.PathInfo.Kind,
                                arguments.owner?.clientid?.Value ?? 0UL,
                                arguments.share_access,
                                arguments.share_deny,
                                cancellationToken)).ConfigureAwait(false);
                    kind = decision.DelegationKind;
                }

                if (kind == NfsDelegationKind.None)
                {
                    return CreateNoDelegation();
                }
            }

            if (!reclaim && _server.OtherListenersConflictWithGrant(_delegations, openedHandle.Target, kind))
            {
                // A client of another listener of this server has the file open, locked, or delegated in a conflicting way.
                return CreateNoDelegation();
            }

            Nfs40DelegationTransitionResult transition = await _stateManager.TryGrantDelegationAsync(
                openStateId,
                kind,
                openedHandle.FileHandle.ToArray(),
                openedHandle.Target.ExportPath,
                openedHandle.Target.SourcePath,
                CreateChangeValue(openedHandle.PathInfo),
                reclaim,
                cancellationToken).ConfigureAwait(false);
            if (transition.DelegationState is null)
            {
                return CreateNoDelegation();
            }

            if (transition.DelegationState.RecallRequested)
            {
                // RFC 7530 10.2.1: a reclaimed delegation granted with recall set is still recalled by the server.
                _delegations.RequestRun();
            }

            return CreateDelegation(transition.DelegationState);
        }

        /// <summary>
        /// GETATTR of size or change for a file another client holds a write delegation for (RFC 7530 Sections 10.4.3 and
        /// 18.7.4): asks the holder with CB_GETATTR, and when it does not answer, recalls the delegation and returns
        /// NFS4ERR_DELAY. Returns the path information to encode, or null with the status to return.
        /// </summary>
        private async Task<NfsPathInfo?> ApplyWriteDelegationAttributesAsync(
            Nfs40CompoundResolvedHandle handle,
            bitmap4? request,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            if (!_delegations.Enabled
                || handle.PathInfo.Kind != NfsPathKind.File
                || !RequestsSizeOrChange(request))
            {
                return handle.PathInfo;
            }

            // A write delegation held through another listener of this server is recalled rather than queried (RFC 7530
            // 10.4.3 lets the server recall it); the GETATTR waits for it.
            if (await RecallOtherListenersAsync(handle.Target, true, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            string fileKey = BuildOpenFileKey(handle);
            ulong requester = ResolveRequester(state);
            Nfs40WriteDelegationSnapshot? delegation = _stateManager.FindForeignWriteDelegation(fileKey, requester);
            if (delegation is null)
            {
                return handle.PathInfo;
            }

            if (delegation.RecallRequested)
            {
                return null;
            }

            Nfs40CallbackAttributes? attributes = await _delegations.GetAttributesAsync(delegation, cancellationToken).ConfigureAwait(false);
            if (attributes is null)
            {
                // RFC 7530 10.4.3: the server may recall instead; GETATTR waits for the return or revocation.
                IReadOnlyList<Nfs40DelegationRecallInfo> recalls = _stateManager.RequestConflictRecalls(fileKey, requester, true);
                await _delegations.StartRecallsAsync(recalls, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false);
                return null;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            bool sizeDiffers = attributes.Size.HasValue && attributes.Size.Value != handle.PathInfo.Length;
            ulong? change = _stateManager.RecordCallbackAttributes(
                delegation.TokenKey,
                attributes.Change,
                sizeDiffers,
                Math.Max(CreateChangeValue(handle.PathInfo), unchecked((ulong)now.UtcTicks)));
            if (!change.HasValue)
            {
                return handle.PathInfo;
            }

            // RFC 7530 10.4.3: the file is modified at the client: report the client's size, a change value greater than
            // the last one reported, and time_modify and time_metadata of now.
            DateTimeOffset reportedTime = new DateTimeOffset(unchecked((long)change.Value), TimeSpan.Zero);
            NfsPathInfo info = handle.PathInfo;
            return new NfsPathInfo(
                info.Path,
                info.Kind,
                attributes.Size ?? info.Length,
                info.AccessTimeUtc,
                reportedTime,
                reportedTime,
                info.Mode,
                info.Identity)
            {
                LinkCount = info.LinkCount,
                Uid = info.Uid,
                Gid = info.Gid,
                FileId = info.FileId,
                SpecialFileKind = info.SpecialFileKind,
            };
        }

        /// <summary>
        /// Records which client last used this connection, so an operation that names no client (GETATTR) can still be
        /// told apart from the delegation holder's own requests.
        /// </summary>
        private void RememberConnectionClient(Nfs40CompoundState state)
        {
            RpcServerConnectionChannel? channel = RpcServerConnectionChannel.Current;
            if (state.LastClientId == 0UL || channel is null || !_delegations.Enabled)
            {
                return;
            }

            if (_ClientsByConnection.TryAdd(channel.Identity, state.LastClientId))
            {
                string identity = channel.Identity;
                channel.ClosedToken.Register(() => _ClientsByConnection.TryRemove(identity, out _));
            }
            else
            {
                _ClientsByConnection[channel.Identity] = state.LastClientId;
            }
        }

        /// <summary>
        /// The client an operation comes from: the one the COMPOUND named, or else the one that last used the connection.
        /// Zero when unknown, which conflicts with every delegation.
        /// </summary>
        private ulong ResolveRequester(Nfs40CompoundState state)
        {
            if (state.LastClientId != 0UL)
            {
                return state.LastClientId;
            }

            RpcServerConnectionChannel? channel = RpcServerConnectionChannel.Current;
            return channel is not null && _ClientsByConnection.TryGetValue(channel.Identity, out ulong clientId) ? clientId : 0UL;
        }

        private static bool RequestsSizeOrChange(bitmap4? request)
        {
            uint[] words = request?.Value ?? Array.Empty<uint>();
            if (words.Length == 0)
            {
                return false;
            }

            uint mask = (1U << (int)Nfs40Constants.FATTR4_CHANGE) | (1U << (int)Nfs40Constants.FATTR4_SIZE);
            return (words[0] & mask) != 0U;
        }

        /// <summary>
        /// The change attribute value the server reports for a file (the same value <see cref="Nfs40AttributeEncoder"/> encodes).
        /// </summary>
        private static ulong CreateChangeValue(NfsPathInfo pathInfo)
        {
            DateTimeOffset changeTimeUtc = pathInfo.ChangeTimeUtc ?? pathInfo.ModificationTimeUtc ?? pathInfo.AccessTimeUtc ?? DateTimeOffset.UnixEpoch;
            return unchecked((ulong)changeTimeUtc.UtcTicks);
        }
    }
}
