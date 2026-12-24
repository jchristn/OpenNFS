namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// The delegation parts of the NFSv4.1 and NFSv4.2 operations (RFC 8881 Sections 10.2 to 10.4): the delegation in
    /// OPEN, DELEGRETURN, WANT_DELEGATION, and the recall that READ, WRITE, SETATTR, REMOVE, RENAME, LINK, and OPEN of
    /// another client cause.
    /// </summary>
    internal sealed class Nfs41DelegationOperations
    {
        private const uint WantMask = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_DELEG_MASK;
        private readonly Nfs41OperationServices _Services;

        internal Nfs41DelegationOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        private Nfs41DelegationService Delegations => _Services.Delegations;

        /// <summary>
        /// The OPEN_DELEGATE_NONE or OPEN_DELEGATE_NONE_EXT result of an OPEN that grants nothing (RFC 8881 Section
        /// 18.16.3): NONE_EXT with the reason whenever the client expressed a want.
        /// </summary>
        internal static open_delegation4 CreateNoDelegation(uint want, why_no_delegation4 why)
        {
            if (want == 0U)
            {
                return new open_delegation4 { delegation_type = open_delegation_type4.OPEN_DELEGATE_NONE };
            }

            return new open_delegation4
            {
                delegation_type = open_delegation_type4.OPEN_DELEGATE_NONE_EXT,
                od_whynone = new open_none_delegation4
                {
                    ond_why = why,
                    ond_server_will_push_deleg = false,
                    ond_server_will_signal_avail = false,
                },
            };
        }

        /// <summary>
        /// Recalls the delegations of other clients an OPEN conflicts with (RFC 8881 Sections 10.4 and 18.16.4). Returns
        /// NFS4ERR_DELAY while any is outstanding, or NFS4_OK.
        /// </summary>
        internal async Task<nfsstat4> CheckOpenConflictsAsync(Nfs41ClientRecord client, Nfs41ResolvedHandle file, uint access, uint deny, CancellationToken cancellationToken)
        {
            if (!Delegations.Enabled)
            {
                return nfsstat4.NFS4_OK;
            }

            IReadOnlyList<Nfs41DelegationStateRecord> recalls = _Services.State.CollectOpenConflicts(client, file.FileKey, access, deny);
            bool outstanding = recalls.Count > 0;
            if (outstanding)
            {
                await Delegations.StartRecallsAsync(recalls, NfsDelegationRecallReason.OpenConflict, cancellationToken).ConfigureAwait(false);
            }

            // RFC 8881 18.16.4: an open for read that denies nothing conflicts only with write delegations.
            bool readOnly = (access & (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE) == 0U
                && (deny & (uint)Nfs41Constants.OPEN4_SHARE_DENY_READ) == 0U;
            if (file.PathInfo.Kind == NfsPathKind.File
                && await _Services.ServerInstance.RecallOtherListenersAsync(Delegations, file.Target, readOnly, NfsDelegationRecallReason.OpenConflict, cancellationToken).ConfigureAwait(false) > 0)
            {
                outstanding = true;
            }

            return outstanding ? nfsstat4.NFS4ERR_DELAY : nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// The delegation part of a successful OPEN (RFC 8881 Sections 10.4 and 18.16.3).
        /// </summary>
        internal async Task<open_delegation4> GrantForOpenAsync(
            Nfs41ClientRecord client,
            Nfs41ResolvedHandle file,
            uint access,
            uint deny,
            uint want,
            open_delegation_type4? reclaimType,
            CancellationToken cancellationToken)
        {
            bool reclaim = reclaimType.HasValue && reclaimType.Value != open_delegation_type4.OPEN_DELEGATE_NONE;
            if (want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_NO_DELEG && !reclaim)
            {
                return CreateNoDelegation(want, why_no_delegation4.WND4_NOT_WANTED);
            }

            if (want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_CANCEL && !reclaim)
            {
                // No wants are ever registered, so there is nothing to cancel.
                return CreateNoDelegation(want, why_no_delegation4.WND4_CANCELLED);
            }

            if (!Delegations.Enabled && !reclaim)
            {
                return CreateNoDelegation(want, why_no_delegation4.WND4_NOT_SUPP_FTYPE);
            }

            NfsDelegationKind kind;
            if (reclaim)
            {
                kind = reclaimType == open_delegation_type4.OPEN_DELEGATE_WRITE ? NfsDelegationKind.Write : NfsDelegationKind.Read;
            }
            else
            {
                bool writes = (access & (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE) != 0U;
                kind = want switch
                {
                    (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG => NfsDelegationKind.Read,
                    (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG => NfsDelegationKind.Write,
                    _ => writes ? NfsDelegationKind.Write : NfsDelegationKind.Read,
                };

                why_no_delegation4? refused = CheckSettings(kind, want);
                if (refused.HasValue)
                {
                    return CreateNoDelegation(want, refused.Value);
                }

                if (_Services.ServerInstance.Capabilities.Delegations is not null)
                {
                    // The host decides first; NONE from it is a resource refusal.
                    NfsAcquireDelegationResponse decision = await _Services.ServerInstance.Capabilities.TrackedDelegations!.AcquireDelegationAsync(
                        new NfsAcquireDelegationRequest(
                            file.Target.ExportPath,
                            file.Target.SourcePath,
                            file.PathInfo.Kind,
                            client.ClientId,
                            access | want,
                            deny,
                            cancellationToken)).ConfigureAwait(false);
                    if (decision.DelegationKind == NfsDelegationKind.None
                        || (want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG && decision.DelegationKind != NfsDelegationKind.Write))
                    {
                        return CreateNoDelegation(want, why_no_delegation4.WND4_RESOURCE);
                    }

                    if (want != (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG)
                    {
                        kind = decision.DelegationKind;
                    }
                }
            }

            if (!reclaim && _Services.ServerInstance.OtherListenersConflictWithGrant(Delegations, file.Target, kind))
            {
                // A client of another listener of this server (NFSv4.0, or the separate NFSv4.2 listener) has the file
                // open, locked, or delegated in a conflicting way.
                return CreateNoDelegation(want, why_no_delegation4.WND4_CONTENTION);
            }

            Nfs41DelegationDecision granted = await _Services.State.TryGrantDelegationAsync(
                client,
                file,
                kind,
                Nfs41AttributeEncoder.CreateChangeId(file.PathInfo),
                reclaim,
                cancellationToken).ConfigureAwait(false);
            if (granted.Delegation is null)
            {
                if (granted.Why == why_no_delegation4.WND4_RESOURCE && Delegations.Enabled)
                {
                    // RFC 8881 20.6: at the limit, ask the client to give back delegations it does not need.
                    Delegations.RequestRecallAny(client);
                }

                return CreateNoDelegation(want, granted.Why);
            }

            if (granted.Delegation.RecallRequested)
            {
                // RFC 8881 10.2.1: a reclaim granted while the backchannel is unproven carries recall set, and the server
                // still recalls it.
                Delegations.RequestRun();
            }

            return CreateDelegation(granted.Delegation);
        }

        /// <summary>
        /// DELEGRETURN (RFC 8881 Section 18.6).
        /// </summary>
        internal async Task<nfs_resop4> DelegationReturnAsync(DELEGRETURN4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            stateid4? effective = environment.ResolveStateIdArgument(arguments?.deleg_stateid);
            if (effective is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DELEGRETURN, nfsstat4.NFS4ERR_BAD_STATEID);
            }

            nfsstat4 status = _Services.State.ReturnDelegation(client, effective, current.FileKey, out Nfs41DelegationStateRecord? returned);
            if (status == nfsstat4.NFS4_OK && returned is not null && _Services.ServerInstance.Capabilities.Delegations is not null)
            {
                await _Services.ServerInstance.Capabilities.TrackedDelegations!.ReturnDelegationAsync(
                    new NfsReturnDelegationRequest(
                        returned.Handle.Target.ExportPath,
                        returned.Handle.Target.SourcePath,
                        client.ClientId,
                        returned.DelegationKind,
                        returned.Other,
                        environment.CancellationToken)).ConfigureAwait(false);
            }

            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DELEGRETURN, status);
        }

        /// <summary>
        /// WANT_DELEGATION (RFC 8881 Section 18.49). NFS4ERR_NOTSUPP while delegations are off.
        /// </summary>
        internal async Task<nfs_resop4> WantDelegationAsync(WANT_DELEGATION4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 8881 15.1.2.8: an operation that works on the current filehandle is NFS4ERR_NOFILEHANDLE without one.
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (!Delegations.Enabled)
            {
                // RFC 8881 Section 17: WANT_DELEGATION is OPTIONAL.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION);
            }

            if (arguments?.wda_claim?.dc_claim is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_BADXDR);
            }

            // RFC 8881 18.49.3: share access bits and WANT_NO_DELEG are ignored; no other want is NFS4ERR_INVAL.
            uint want = arguments.wda_want & WantMask;
            if (want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_NO_DELEG)
            {
                want = 0U;
            }

            if (want == 0U || want > (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_CANCEL)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_INVAL);
            }

            open_claim_type4 claim = arguments.wda_claim.dc_claim.Value;
            open_delegation_type4? reclaimType = null;
            switch (claim)
            {
                case open_claim_type4.CLAIM_FH:
                    nfsstat4 graceStatus = _Services.State.CheckLockingAllowed(client);
                    if (graceStatus != nfsstat4.NFS4_OK)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, graceStatus);
                    }

                    break;
                case open_claim_type4.CLAIM_PREVIOUS:
                    nfsstat4 reclaimStatus = await _Services.State.CheckReclaimAsync(client, true, Array.Empty<byte>(), null, 0U, 0U, environment.CancellationToken).ConfigureAwait(false);
                    if (reclaimStatus != nfsstat4.NFS4_OK)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, reclaimStatus);
                    }

                    reclaimType = arguments.wda_claim.dc_delegate_type;
                    if (reclaimType != open_delegation_type4.OPEN_DELEGATE_READ && reclaimType != open_delegation_type4.OPEN_DELEGATE_WRITE)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_INVAL);
                    }

                    break;
                case open_claim_type4.CLAIM_DELEG_PREV_FH:
                    // RFC 8881 18.16.3 Table 19: the _PREV claims are OPTIONAL, and this server does not support them.
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_NOTSUPP);
                default:
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, nfsstat4.NFS4ERR_INVAL);
            }

            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(current, environment.CancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WANT_DELEGATION, refreshed.Status);
            }

            Nfs41ResolvedHandle file = refreshed.Handle;
            open_delegation4 result;
            if (file.PathInfo.Kind == NfsPathKind.Directory)
            {
                result = CreateNoDelegation(want, why_no_delegation4.WND4_IS_DIR);
            }
            else if (file.PathInfo.Kind != NfsPathKind.File)
            {
                // RFC 8881 18.49.3: write delegations are not available for files that are not writable; this server
                // grants delegations on regular files only.
                result = CreateNoDelegation(
                    want,
                    want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG ? why_no_delegation4.WND4_WRITE_DELEG_NOT_SUPP_FTYPE : why_no_delegation4.WND4_NOT_SUPP_FTYPE);
            }
            else
            {
                uint access = want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG
                    ? (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH
                    : (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
                result = await GrantForOpenAsync(client, file, access, 0U, want, reclaimType, environment.CancellationToken).ConfigureAwait(false);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_WANT_DELEGATION,
                opwant_delegation = new WANT_DELEGATION4res { wdr_status = nfsstat4.NFS4_OK, wdr_resok4 = result },
            };
        }

        /// <summary>
        /// Recalls the delegations of other clients an operation conflicts with (RFC 8881 Section 10.4.4 and 10.2):
        /// WRITE and SETATTR conflict with every delegation, READ with write delegations, and REMOVE, RENAME, and LINK with
        /// every delegation on the files they name. Returns an NFS4ERR_DELAY result while a recall is outstanding, or null
        /// to run the operation.
        /// </summary>
        internal async Task<nfs_resop4?> CheckConflictsAsync(nfs_opnum4 operation, nfs_argop4 arguments, Nfs41CompoundEnvironment environment)
        {
            // Without local delegations, only another listener of this server or a store shared with other instances can
            // hold a conflicting one.
            if (!Delegations.Enabled
                || environment.Client is null
                || (!_Services.State.HasDelegations() && !HasSharedStore() && !_Services.ServerInstance.OtherListenersHoldDelegations(Delegations)))
            {
                return null;
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return null;
            }

            ulong requester = environment.Client.ClientId;
            CancellationToken cancellationToken = environment.CancellationToken;
            bool outstanding;
            switch (operation)
            {
                case nfs_opnum4.OP_WRITE:
                    outstanding = await Delegations.RecallConflictsAsync(requester, current, false, IsSpecial(arguments.opwrite?.stateid), NfsDelegationRecallReason.Write, cancellationToken).ConfigureAwait(false);
                    break;
                case nfs_opnum4.OP_READ:
                    outstanding = await Delegations.RecallConflictsAsync(requester, current, true, IsSpecial(arguments.opread?.stateid), NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false);
                    break;
                case nfs_opnum4.OP_SETATTR:
                    outstanding = await Delegations.RecallConflictsAsync(requester, current, false, true, NfsDelegationRecallReason.SetAttributes, cancellationToken).ConfigureAwait(false);
                    break;
                case nfs_opnum4.OP_REMOVE:
                    outstanding = await RecallForEntryAsync(requester, current, arguments.opremove?.target, NfsDelegationRecallReason.Remove, cancellationToken).ConfigureAwait(false);
                    break;
                case nfs_opnum4.OP_RENAME:
                    Nfs41ResolvedHandle? saved = environment.State.SavedHandle;
                    outstanding = saved is not null
                        && await RecallForEntryAsync(requester, saved, arguments.oprename?.oldname, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
                    outstanding |= await RecallForEntryAsync(requester, current, arguments.oprename?.newname, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
                    break;
                case nfs_opnum4.OP_LINK:
                    Nfs41ResolvedHandle? source = environment.State.SavedHandle;
                    outstanding = source is not null
                        && await Delegations.RecallConflictsAsync(requester, source, false, true, NfsDelegationRecallReason.Link, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    return null;
            }

            return outstanding ? Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_DELAY) : null;
        }

        /// <summary>
        /// GETATTR of size or change on a file another client holds a write delegation for (RFC 8881 Section 10.4.3).
        /// Returns the handle to encode, or null for NFS4ERR_DELAY.
        /// </summary>
        internal Task<Nfs41ResolvedHandle?> ApplyWriteDelegationAttributesAsync(Nfs41CompoundEnvironment environment, Nfs41ResolvedHandle handle, bitmap4? request)
        {
            if (!Delegations.Enabled)
            {
                return Task.FromResult<Nfs41ResolvedHandle?>(handle);
            }

            return Delegations.ApplyWriteDelegationAttributesAsync(environment.Client?.ClientId ?? 0UL, handle, request, environment.CancellationToken);
        }

        private static bool IsSpecial(stateid4? stateId)
        {
            if (stateId?.other is not byte[] other)
            {
                return false;
            }

            for (int index = 0; index < other.Length; index++)
            {
                if (other[index] != 0 && other[index] != 0xFF)
                {
                    return false;
                }
            }

            return true;
        }

        private static open_delegation4 CreateDelegation(Nfs41DelegationStateRecord delegation)
        {
            if (delegation.DelegationKind == NfsDelegationKind.Write)
            {
                return new open_delegation4
                {
                    delegation_type = open_delegation_type4.OPEN_DELEGATE_WRITE,
                    write = new open_write_delegation4
                    {
                        stateid = delegation.ToStateId(),
                        recall = delegation.RecallRequested,
                        space_limit = new nfs_space_limit4 { limitby = limit_by4.NFS_LIMIT_SIZE, filesize = ulong.MaxValue },
                        permissions = CreatePermissions(),
                    },
                };
            }

            return new open_delegation4
            {
                delegation_type = open_delegation_type4.OPEN_DELEGATE_READ,
                read = new open_read_delegation4
                {
                    stateid = delegation.ToStateId(),
                    recall = delegation.RecallRequested,
                    permissions = CreatePermissions(),
                },
            };
        }

        private static nfsace4 CreatePermissions()
        {
            // RFC 8881 10.4.1: an ACE that grants nothing, so the client asks the server with ACCESS for every user
            // instead of deciding access locally.
            return new nfsace4
            {
                type = new acetype4 { Value = (uint)Nfs41Constants.ACE4_ACCESS_ALLOWED_ACE_TYPE },
                flag = new aceflag4 { Value = 0U },
                access_mask = new acemask4 { Value = 0U },
                who = new utf8str_mixed { Value = new utf8string { Value = Encoding.UTF8.GetBytes(string.Empty) } },
            };
        }

        private why_no_delegation4? CheckSettings(NfsDelegationKind kind, uint want)
        {
            NfsDelegationSettings settings = _Services.ServerInstance.Settings.Delegations;
            bool hostDecides = _Services.ServerInstance.Capabilities.Delegations is not null;
            if (kind == NfsDelegationKind.Write && !settings.AllowWriteDelegations && !hostDecides)
            {
                return want == (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_WRITE_DELEG ? why_no_delegation4.WND4_WRITE_DELEG_NOT_SUPP_FTYPE : why_no_delegation4.WND4_RESOURCE;
            }

            if (kind == NfsDelegationKind.Read && !settings.AllowReadDelegations && !hostDecides)
            {
                return why_no_delegation4.WND4_RESOURCE;
            }

            return null;
        }

        private bool HasSharedStore()
        {
            return _Services.ServerInstance.Settings.State.Store is not null;
        }

        private async Task<bool> RecallForEntryAsync(ulong requester, Nfs41ResolvedHandle directory, component4? name, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            if (directory.PathInfo.Kind != NfsPathKind.Directory || Nfs41OperationSupport.TryReadComponent(name, out string entry) != nfsstat4.NFS4_OK)
            {
                return false;
            }

            Nfs41HandleResolution child = await _Services.Handles.LookupChildAsync(directory, entry, cancellationToken).ConfigureAwait(false);
            return child.Handle is not null
                && await Delegations.RecallConflictsAsync(requester, child.Handle, false, true, reason, cancellationToken).ConfigureAwait(false);
        }
    }
}
