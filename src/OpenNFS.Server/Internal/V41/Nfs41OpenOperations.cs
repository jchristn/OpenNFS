namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    /// <summary>
    /// OPEN, CLOSE, OPEN_DOWNGRADE and DELEGRETURN (RFC 8881 Sections 18.16, 18.2, 18.18 and 18.6).
    /// This server grants no delegations, so every OPEN answers OPEN_DELEGATE_NONE.
    /// </summary>
    internal sealed class Nfs41OpenOperations
    {
        private const uint ShareAccessMask = 0xFFU;
        private const int MaximumNameLockAttempts = 3;
        private const uint WantMask = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_DELEG_MASK;
        private const uint WantFlagMask =
            (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_SIGNAL_DELEG_WHEN_RESRC_AVAIL
            | (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_PUSH_DELEG_WHEN_UNCONTENDED;

        private readonly Nfs41OperationServices _Services;

        internal Nfs41OpenOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal static nfsstat4 ValidateShare(uint shareAccess, uint shareDeny, bool allowWants, out uint access, out uint want)
        {
            access = shareAccess & ShareAccessMask;
            want = shareAccess & WantMask;
            uint other = shareAccess & ~(ShareAccessMask | WantMask | WantFlagMask);
            if (access == 0U || access > 3U || other != 0U)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (!allowWants && (want != 0U || (shareAccess & WantFlagMask) != 0U))
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (want > (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_CANCEL)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (shareDeny > 3U)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            return nfsstat4.NFS4_OK;
        }

        internal async Task<nfs_resop4> OpenAsync(OPEN4args? arguments, Nfs41CompoundEnvironment environment)
        {
            State.NfsRemovedFileCoordinator? removedFiles = _Services.RemovedFiles;
            if (removedFiles is null || !removedFiles.RetainsRemovedFiles || environment.State.CurrentHandle is null)
            {
                return await OpenUnderNameLockAsync(arguments, environment).ConfigureAwait(false);
            }

            // RFC 8881 18.25: a REMOVE of an open file keeps it until the last CLOSE. The OPEN holds the name it opens from
            // the lookup until its state is recorded, so a REMOVE on another connection either sees the open and keeps
            // the file, or removes the name first and this OPEN gets NFS4ERR_NOENT; it never yields an open of a file
            // that was removed without being kept.
            for (int attempt = 0; attempt < MaximumNameLockAttempts; attempt++)
            {
                string? name = await GetOpenNameAsync(arguments, environment).ConfigureAwait(false);
                using State.NfsSourcePathLock names = await removedFiles.LockNamesAsync(new string?[] { name }, environment.CancellationToken).ConfigureAwait(false);
                names.EnterFlow();
                string? lockedName = await GetOpenNameAsync(arguments, environment).ConfigureAwait(false);
                if (name is null || string.Equals(name, lockedName, StringComparison.Ordinal) || attempt == MaximumNameLockAttempts - 1)
                {
                    return await OpenUnderNameLockAsync(arguments, environment).ConfigureAwait(false);
                }
            }

            return await OpenUnderNameLockAsync(arguments, environment).ConfigureAwait(false);
        }

        private async Task<string?> GetOpenNameAsync(OPEN4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null || arguments?.claim?.claim is null)
            {
                return null;
            }

            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(current, environment.CancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is null)
            {
                return null;
            }

            string sourcePath = refreshed.Handle.Target.SourcePath;
            if (arguments.claim.claim.Value != open_claim_type4.CLAIM_NULL)
            {
                return sourcePath;
            }

            return Nfs41OperationSupport.TryReadComponent(arguments.claim.file, out string entryName) == nfsstat4.NFS4_OK
                ? NfsSourcePath.Combine(sourcePath, entryName)
                : null;
        }

        private async Task<nfs_resop4> OpenUnderNameLockAsync(OPEN4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (arguments?.owner?.Value?.owner is null || arguments.openhow?.opentype is null || arguments.claim?.claim is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 shareStatus = ValidateShare(arguments.share_access, arguments.share_deny, true, out uint access, out uint want);
            if (shareStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, shareStatus);
            }

            uint deny = arguments.share_deny;
            byte[] owner = arguments.owner.Value.owner;
            bool create = arguments.openhow.opentype.Value == opentype4.OPEN4_CREATE;
            open_claim_type4 claim = arguments.claim.claim.Value;
            createhow4? how = arguments.openhow.how;
            if (create && how?.mode is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs41OpenTarget target;
            stateid4? delegateStateId = null;
            switch (claim)
            {
                case open_claim_type4.CLAIM_NULL:
                    target = await ResolveNamedTargetAsync(current, arguments.claim.file, create, cancellationToken).ConfigureAwait(false);
                    break;
                case open_claim_type4.CLAIM_FH:
                    if (create)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_INVAL);
                    }

                    target = await ResolveHandleTargetAsync(current, cancellationToken).ConfigureAwait(false);
                    break;
                case open_claim_type4.CLAIM_PREVIOUS:
                    if (arguments.claim.delegate_type is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_BADXDR);
                    }

                    target = await ResolveHandleTargetAsync(current, cancellationToken).ConfigureAwait(false);
                    break;
                case open_claim_type4.CLAIM_DELEGATE_CUR:
                    // RFC 8881 18.16.3: the current filehandle is the directory and the claim names the file and the
                    // delegation stateid the client holds on it.
                    if (create || arguments.claim.delegate_cur_info?.delegate_stateid is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, create ? nfsstat4.NFS4ERR_INVAL : nfsstat4.NFS4ERR_BADXDR);
                    }

                    target = await ResolveNamedTargetAsync(current, arguments.claim.delegate_cur_info.file, false, cancellationToken).ConfigureAwait(false);
                    delegateStateId = arguments.claim.delegate_cur_info.delegate_stateid;
                    break;
                case open_claim_type4.CLAIM_DELEG_CUR_FH:
                    // RFC 8881 18.16.3: the current filehandle is the file the delegation is on.
                    if (create || arguments.claim.oc_delegate_stateid is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, create ? nfsstat4.NFS4ERR_INVAL : nfsstat4.NFS4ERR_BADXDR);
                    }

                    target = await ResolveHandleTargetAsync(current, cancellationToken).ConfigureAwait(false);
                    delegateStateId = arguments.claim.oc_delegate_stateid;
                    break;
                case open_claim_type4.CLAIM_DELEGATE_PREV:
                case open_claim_type4.CLAIM_DELEG_PREV_FH:
                    // RFC 8881 18.16.3 Table 19: support for these claims is OPTIONAL.
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_NOTSUPP);
                default:
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_INVAL);
            }

            if (target.Status != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, target.Status);
            }

            bool reclaim = claim == open_claim_type4.CLAIM_PREVIOUS;
            open_delegation_type4? reclaimType = reclaim ? arguments.claim.delegate_type : null;
            if (reclaim
                && reclaimType != open_delegation_type4.OPEN_DELEGATE_NONE
                && reclaimType != open_delegation_type4.OPEN_DELEGATE_READ
                && reclaimType != open_delegation_type4.OPEN_DELEGATE_WRITE)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_INVAL);
            }

            bool delegateCurrent = delegateStateId is not null;
            if (delegateCurrent)
            {
                // RFC 8881 10.2.1 and 18.16.3: the stateid must be a delegation of this client on this file. These claims
                // turn a delegated open into a real one, so they are allowed in the grace period too.
                nfsstat4 delegateStatus = target.Existing is null
                    ? nfsstat4.NFS4ERR_NOENT
                    : _Services.State.ValidateDelegateCurrentClaim(client, environment.ResolveStateIdArgument(delegateStateId), target.Existing.FileKey);
                if (delegateStatus != nfsstat4.NFS4_OK)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, delegateStatus);
                }
            }

            await _Services.State.RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            nfsstat4 graceStatus = reclaim
                ? await _Services.State.CheckReclaimAsync(client, true, owner, target.Existing, access, deny, cancellationToken).ConfigureAwait(false)
                : delegateCurrent ? nfsstat4.NFS4_OK : _Services.State.CheckLockingAllowed(client);
            if (graceStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, graceStatus);
            }

            // NfsStateLimits: refuse before a file is created for an OPEN the state table has no room for.
            nfsstat4 capacityStatus = _Services.State.CheckOpenCapacity(client, owner, target.Existing?.FileKey ?? string.Empty);
            if (capacityStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, capacityStatus);
            }

            Nfs41ResolvedHandle exportAnchor = target.Existing ?? target.Directory!;
            bool wantsWrite = (access & (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE) != 0U;
            if (exportAnchor.Export.ReadOnly && (wantsWrite || (create && target.Existing is null)))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_ROFS);
            }

            Nfs41OpenCreation creation;
            if (create)
            {
                creation = await CreateOrOpenAsync(target, how!, environment.MinorVersion, cancellationToken).ConfigureAwait(false);
            }
            else if (target.Existing is null)
            {
                creation = Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_NOENT);
            }
            else
            {
                creation = new Nfs41OpenCreation(nfsstat4.NFS4_OK, target.Existing, false, Array.Empty<int>(), null);
            }

            if (creation.Status != nfsstat4.NFS4_OK || creation.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, creation.Status);
            }

            Nfs41ResolvedHandle file = creation.Handle;
            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(file.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, typeStatus);
            }

            // A file this OPEN created, now or in the exclusive create it repeats, belongs to the caller whatever its mode says.
            bool createdByCaller = create && (creation.Created || how!.mode is createmode4.EXCLUSIVE4 or createmode4.EXCLUSIVE4_1);
            if (!createdByCaller
                && !await NfsHostExtensionCalls.MayOpenAsync(_Services.Host.Settings, file.Target.SourcePath, file.PathInfo.Kind, access, reclaim, cancellationToken).ConfigureAwait(false))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, nfsstat4.NFS4ERR_ACCESS);
            }

            if (!reclaim && !delegateCurrent)
            {
                // RFC 8881 10.4 and 18.16.4: an OPEN that conflicts with another client's delegation waits for its recall.
                nfsstat4 delegationStatus = await _Services.DelegationOperations.CheckOpenConflictsAsync(client, file, access, deny, cancellationToken).ConfigureAwait(false);
                if (delegationStatus != nfsstat4.NFS4_OK)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, delegationStatus);
                }
            }

            nfsstat4 commitStatus = _Services.State.CommitOpen(client, owner, file, access, deny, out stateid4? stateId, out Nfs41OpenCommit? commit);
            if (commitStatus != nfsstat4.NFS4_OK || stateId is null || commit is null)
            {
                // RFC 8881 8.4.3: a reclaim that conflicts with state already granted is NFS4ERR_RECLAIM_CONFLICT.
                nfsstat4 openStatus = reclaim && commitStatus == nfsstat4.NFS4ERR_SHARE_DENIED ? nfsstat4.NFS4ERR_RECLAIM_CONFLICT : commitStatus;
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, openStatus);
            }

            // The share reservation must also hold against the opens of other instances that share the state store.
            NfsStateConflictKind storeConflict = await _Services.State.PublishOpenAsync(commit, cancellationToken).ConfigureAwait(false);
            if (storeConflict != NfsStateConflictKind.None)
            {
                nfsstat4 conflictStatus = reclaim
                    ? nfsstat4.NFS4ERR_RECLAIM_CONFLICT
                    : storeConflict == NfsStateConflictKind.Delegation ? nfsstat4.NFS4ERR_DELAY : nfsstat4.NFS4ERR_SHARE_DENIED;
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN, conflictStatus);
            }

            await _Services.RetainedObjects.RetainAsync(file, cancellationToken).ConfigureAwait(false);

            if (creation.TruncateUpdate is not null)
            {
                // UNCHECKED4 against an existing file with size zero in createattrs truncates it (RFC 8881 18.16.3).
                await Nfs41AttributeApplier.ApplyAsync(_Services.Host, file, creation.TruncateUpdate, cancellationToken).ConfigureAwait(false);
            }

            NfsPathInfo directoryBefore = target.Directory?.PathInfo ?? file.PathInfo;
            NfsPathInfo directoryAfter = directoryBefore;
            if (target.Directory is not null && creation.Created)
            {
                Nfs41HandleResolution refreshedDirectory = await _Services.Handles.RefreshAsync(target.Directory, cancellationToken).ConfigureAwait(false);
                directoryAfter = refreshedDirectory.Handle?.PathInfo ?? directoryBefore;
            }

            Nfs41HandleResolution refreshedFile = await _Services.Handles.RefreshAsync(file, cancellationToken).ConfigureAwait(false);
            environment.State.SetCurrentHandle(refreshedFile.Handle ?? file);
            environment.State.SetCurrentStateId(stateId);

            // RFC 8881 18.16.3: CLAIM_DELEGATE_CUR and CLAIM_DELEG_CUR_FH never grant another delegation.
            open_delegation4 delegation = delegateCurrent
                ? Nfs41DelegationOperations.CreateNoDelegation(want, why_no_delegation4.WND4_NOT_WANTED)
                : await _Services.DelegationOperations.GrantForOpenAsync(client, refreshedFile.Handle ?? file, access, deny, want, reclaimType, cancellationToken).ConfigureAwait(false);

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_OPEN,
                opopen = new OPEN4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new OPEN4resok
                    {
                        stateid = stateId,
                        cinfo = Nfs41OperationSupport.CreateChangeInfo(directoryBefore, directoryAfter),
                        rflags = (uint)Nfs41Constants.OPEN4_RESULT_LOCKTYPE_POSIX,
                        attrset = Nfs41AttributeEncoder.CreateBitmap(creation.SetAttributeIds),
                        delegation = delegation,
                    },
                },
            };
        }

        internal nfs_resop4 Close(CLOSE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41StateLookup lookup = ResolveOpenState(arguments?.open_stateid, environment, nfs_opnum4.OP_CLOSE, out nfs_resop4? failure);
            if (failure is not null)
            {
                return failure;
            }

            nfsstat4 status = _Services.State.Close((Nfs41OpenStateRecord)lookup.State!, out stateid4? closed);
            if (status != nfsstat4.NFS4_OK || closed is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_CLOSE, status);
            }

            environment.State.SetCurrentStateId(closed);
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_CLOSE,
                opclose = new CLOSE4res { status = nfsstat4.NFS4_OK, open_stateid = closed },
            };
        }

        internal nfs_resop4 Downgrade(OPEN_DOWNGRADE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41StateLookup lookup = ResolveOpenState(arguments?.open_stateid, environment, nfs_opnum4.OP_OPEN_DOWNGRADE, out nfs_resop4? failure);
            if (failure is not null)
            {
                return failure;
            }

            nfsstat4 shareStatus = ValidateShare(arguments!.share_access, arguments.share_deny, true, out uint access, out uint _);
            if (shareStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN_DOWNGRADE, shareStatus);
            }

            nfsstat4 status = _Services.State.Downgrade((Nfs41OpenStateRecord)lookup.State!, access, arguments.share_deny, out stateid4? downgraded);
            if (status != nfsstat4.NFS4_OK || downgraded is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_OPEN_DOWNGRADE, status);
            }

            environment.State.SetCurrentStateId(downgraded);
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_OPEN_DOWNGRADE,
                opopen_downgrade = new OPEN_DOWNGRADE4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new OPEN_DOWNGRADE4resok { open_stateid = downgraded },
                },
            };
        }

        private static void WriteVerifierTimes(byte[] verifier, out DateTimeOffset accessTime, out DateTimeOffset modifyTime)
        {
            // The exclusive-create verifier is kept in the seconds of time_access and time_modify, as knfsd does.
            uint first = BinaryPrimitives.ReadUInt32BigEndian(verifier.AsSpan(0, 4));
            uint second = BinaryPrimitives.ReadUInt32BigEndian(verifier.AsSpan(4, 4));
            accessTime = DateTimeOffset.FromUnixTimeSeconds(first);
            modifyTime = DateTimeOffset.FromUnixTimeSeconds(second);
        }

        private static bool MatchesVerifier(NfsPathInfo pathInfo, byte[] verifier)
        {
            WriteVerifierTimes(verifier, out DateTimeOffset accessTime, out DateTimeOffset modifyTime);
            return pathInfo.AccessTimeUtc.HasValue
                && pathInfo.ModificationTimeUtc.HasValue
                && pathInfo.AccessTimeUtc.Value.ToUnixTimeSeconds() == accessTime.ToUnixTimeSeconds()
                && pathInfo.ModificationTimeUtc.Value.ToUnixTimeSeconds() == modifyTime.ToUnixTimeSeconds();
        }

        private Nfs41StateLookup ResolveOpenState(stateid4? stateId, Nfs41CompoundEnvironment environment, nfs_opnum4 operation, out nfs_resop4? failure)
        {
            failure = null;
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                failure = Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION);
                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_OP_NOT_IN_SESSION);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                failure = Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_NOFILEHANDLE);
                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            stateid4? effective = environment.ResolveStateIdArgument(stateId);
            if (effective is null)
            {
                failure = Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BAD_STATEID);
                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
            }

            Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, current.FileKey, false, true, false, false);
            if (lookup.Status != nfsstat4.NFS4_OK || lookup.State is not Nfs41OpenStateRecord)
            {
                nfsstat4 status = lookup.Status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : lookup.Status;
                failure = Nfs41ResultFactory.CreateStatus(operation, status);
            }

            return lookup;
        }

        private async Task<Nfs41OpenTarget> ResolveNamedTargetAsync(Nfs41ResolvedHandle current, component4? file, bool create, CancellationToken cancellationToken)
        {
            Nfs41HandleResolution directory = await _Services.Handles.RefreshAsync(current, cancellationToken).ConfigureAwait(false);
            if (directory.Handle is null)
            {
                return Nfs41OpenTarget.Failure(directory.Status);
            }

            nfsstat4 directoryStatus = Nfs41OperationSupport.RequireDirectory(directory.Handle.PathInfo.Kind);
            if (directoryStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41OpenTarget.Failure(directory.Handle.PathInfo.Kind == NfsPathKind.SymbolicLink ? nfsstat4.NFS4ERR_NOTDIR : directoryStatus);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(file, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                bool missing = nameStatus == nfsstat4.NFS4ERR_BADNAME && !create;
                return Nfs41OpenTarget.Failure(missing ? nfsstat4.NFS4ERR_NOENT : nameStatus);
            }

            Nfs41HandleResolution existing = await _Services.Handles.LookupChildAsync(directory.Handle, name, cancellationToken).ConfigureAwait(false);
            if (existing.Handle is null && existing.Status != nfsstat4.NFS4ERR_NOENT)
            {
                return Nfs41OpenTarget.Failure(existing.Status);
            }

            return new Nfs41OpenTarget(nfsstat4.NFS4_OK, directory.Handle, name, existing.Handle);
        }

        private async Task<Nfs41OpenTarget> ResolveHandleTargetAsync(Nfs41ResolvedHandle current, CancellationToken cancellationToken)
        {
            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(current, cancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is null)
            {
                return Nfs41OpenTarget.Failure(refreshed.Status);
            }

            return new Nfs41OpenTarget(nfsstat4.NFS4_OK, null, null, refreshed.Handle);
        }

        private async Task<Nfs41OpenCreation> CreateOrOpenAsync(Nfs41OpenTarget target, createhow4 how, uint minorVersion, CancellationToken cancellationToken)
        {
            createmode4 mode = how.mode!.Value;
            Nfs41ResolvedHandle? directory = target.Directory;
            if (directory is null || target.Name is null)
            {
                return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_INVAL);
            }

            byte[]? verifier = null;
            fattr4? attributes = null;
            IReadOnlyCollection<int>? allowed = null;
            switch (mode)
            {
                case createmode4.UNCHECKED4:
                case createmode4.GUARDED4:
                    attributes = how.createattrs;
                    if (attributes is null)
                    {
                        return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_BADXDR);
                    }

                    break;
                case createmode4.EXCLUSIVE4:
                    verifier = how.createverf?.Value;
                    break;
                case createmode4.EXCLUSIVE4_1:
                    verifier = how.ch_createboth?.cva_verf?.Value;
                    attributes = how.ch_createboth?.cva_attrs;
                    allowed = Nfs41AttributeEncoder.GetExclusiveCreateAttributeIds(_Services.Host.Capabilities, minorVersion);
                    if (attributes is null)
                    {
                        return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_BADXDR);
                    }

                    break;
                default:
                    return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_INVAL);
            }

            bool exclusive = mode == createmode4.EXCLUSIVE4 || mode == createmode4.EXCLUSIVE4_1;
            if (exclusive && (verifier is null || verifier.Length != 8))
            {
                return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs41SetAttributeUpdate? update = null;
            if (attributes is not null)
            {
                if (!Nfs41AttributeDecoder.TryDecodeSettable(attributes, _Services.Host.Capabilities, allowed, out update, out nfsstat4 attributeStatus, minorVersion) || update is null)
                {
                    return Nfs41OpenCreation.Failure(attributeStatus);
                }
            }

            if (exclusive && _Services.Host.Capabilities.AttributeMutation is null)
            {
                // RFC 8881 18.16.3: a server that cannot store the verifier MUST fail with NFS4ERR_NOTSUPP.
                return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41ResolvedHandle? existing = target.Existing;
            if (existing is not null)
            {
                if (mode == createmode4.GUARDED4)
                {
                    return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_EXIST);
                }

                if (exclusive)
                {
                    if (existing.PathInfo.Kind != NfsPathKind.File || !MatchesVerifier(existing.PathInfo, verifier!))
                    {
                        return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_EXIST);
                    }

                    // A retransmitted exclusive create: the existing file is the one this client created.
                    return new Nfs41OpenCreation(nfsstat4.NFS4_OK, existing, false, VerifierAttributeIds(update), null);
                }

                Nfs41SetAttributeUpdate? truncate = null;
                if (update is not null && update.Size.HasValue && update.Size.Value == 0UL && existing.PathInfo.Kind == NfsPathKind.File)
                {
                    truncate = new Nfs41SetAttributeUpdate(0UL, null, null, null, null, null, null, new[] { (int)Nfs41Constants.FATTR4_SIZE });
                }

                return new Nfs41OpenCreation(nfsstat4.NFS4_OK, existing, false, truncate is null ? Array.Empty<int>() : new[] { (int)Nfs41Constants.FATTR4_SIZE }, truncate);
            }

            NfsCreatePathResponse created;
            try
            {
                created = await _Services.Host.CreatePathAsync(
                    directory.Target.SourcePath,
                    target.Name,
                    NfsPathKind.File,
                    failIfExists: true,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41OpenCreation.Failure(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_NOENT));
            }

            if (!created.CreatedNew && mode == createmode4.GUARDED4)
            {
                return Nfs41OpenCreation.Failure(nfsstat4.NFS4ERR_EXIST);
            }

            Nfs41ResolvedHandle file = await _Services.Handles.CreateWithInfoAsync(
                directory.Export,
                new NfsFileHandleTarget(directory.Target.ExportPath, created.PathInfo.Path),
                created.PathInfo,
                cancellationToken).ConfigureAwait(false);

            List<int> set = new List<int>();
            if (exclusive)
            {
                WriteVerifierTimes(verifier!, out DateTimeOffset accessTime, out DateTimeOffset modifyTime);
                try
                {
                    await _Services.Host.SetAttributesAsync(file.Target.SourcePath, NfsPathKind.File, null, null, accessTime, modifyTime, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    return Nfs41OpenCreation.Failure(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
                }

                set.AddRange(VerifierAttributeIds(null));
            }

            if (update is not null && !update.IsEmpty)
            {
                Nfs41AttributeApplyResult applied = await Nfs41AttributeApplier.ApplyAsync(_Services.Host, file, update, cancellationToken).ConfigureAwait(false);
                set.AddRange(applied.SetAttributeIds);
            }

            set.Sort();
            return new Nfs41OpenCreation(nfsstat4.NFS4_OK, file, created.CreatedNew, set, null);
        }

        private static IReadOnlyList<int> VerifierAttributeIds(Nfs41SetAttributeUpdate? update)
        {
            List<int> ids = new List<int>();
            if (update is not null)
            {
                ids.AddRange(update.AttributeIds);
            }

            ids.Add((int)Nfs41Constants.FATTR4_TIME_ACCESS_SET);
            ids.Add((int)Nfs41Constants.FATTR4_TIME_MODIFY_SET);
            ids.Sort();
            return ids;
        }
    }
}
