namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using static Test.Shared.NfsV40SuiteSupport;

    /// <summary>
    /// Minimal NFSv4.0 client that talks raw COMPOUNDs to one <see cref="ClusterStateNode"/> and tracks open-owner
    /// and lock-owner sequence ids, so cluster tests read as protocol steps.
    /// </summary>
    internal sealed class ClusterStateV40Client
    {
        private static int _NextXid = 0x7A000000;

        private readonly Dictionary<string, uint> _OpenOwnerSequence = new Dictionary<string, uint>(StringComparer.Ordinal);
        private readonly Dictionary<string, uint> _LockOwnerSequence = new Dictionary<string, uint>(StringComparer.Ordinal);
        private readonly Dictionary<string, stateid4> _LockStateIds = new Dictionary<string, stateid4>(StringComparer.Ordinal);
        private readonly string _Identity;
        private readonly byte[] _Verifier;

        internal ClusterStateV40Client(ClusterStateNode node, string identity, byte[] verifier)
        {
            Node = node;
            _Identity = identity;
            _Verifier = verifier;
        }

        internal ClusterStateNode Node { get; private set; }

        internal ulong ClientId { get; private set; }

        internal uint LastOpenFlags { get; private set; }

        internal async Task ConnectAsync(CancellationToken cancellationToken)
        {
            COMPOUND4res setClientIdResult = await SendAsync(
                "setclientid",
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_SETCLIENTID,
                    opsetclientid = CreateSetClientIdArguments(_Identity, _Verifier),
                },
                cancellationToken).ConfigureAwait(false);
            SETCLIENTID4resok resok = setClientIdResult.resarray?[0].opsetclientid?.resok4
                ?? throw new InvalidOperationException("SETCLIENTID failed with " + StatusOf(setClientIdResult) + ".");
            ulong clientId = resok.clientid!.Value;
            COMPOUND4res confirmResult = await SendAsync(
                "setclientid-confirm",
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                    opsetclientid_confirm = CreateSetClientIdConfirmArguments(clientId, resok.setclientid_confirm!.Value!),
                },
                cancellationToken).ConfigureAwait(false);
            if (StatusOf(confirmResult) != nfsstat4.NFS4_OK)
            {
                throw new InvalidOperationException("SETCLIENTID_CONFIRM failed with " + StatusOf(confirmResult) + ".");
            }

            ClientId = clientId;
            _OpenOwnerSequence.Clear();
            _LockOwnerSequence.Clear();
            _LockStateIds.Clear();
        }

        internal async Task FailOverAsync(ClusterStateNode node, CancellationToken cancellationToken)
        {
            Node = node;
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        internal uint PeekOpenSequence(string owner)
        {
            return GetOpenSequence(owner);
        }

        internal void SetOpenSequence(string owner, uint sequence)
        {
            _OpenOwnerSequence[owner] = sequence;
        }

        internal uint PeekLockSequence(string lockOwner)
        {
            return _LockOwnerSequence.TryGetValue(lockOwner, out uint sequence) ? sequence : 1U;
        }

        internal void SetLockSequence(string lockOwner, uint sequence)
        {
            _LockOwnerSequence[lockOwner] = sequence;
        }

        /// <summary>
        /// Drops the lock stateid, so the owner's next LOCK starts from the open again.
        /// </summary>
        internal void ForgetLock(string lockOwner)
        {
            _LockStateIds.Remove(lockOwner);
        }

        internal async Task<nfsstat4> RenewAsync(CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                "renew",
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_RENEW,
                    oprenew = new RENEW4args { clientid = new clientid4 { Value = ClientId } },
                },
                cancellationToken).ConfigureAwait(false);
            return StatusOf(result);
        }

        internal async Task<ClusterStateOpenOutcome> OpenAsync(string owner, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            uint sequence = GetOpenSequence(owner);
            COMPOUND4res result = await SendAsync(
                "open",
                CreatePutFileHandleArgop(Node.DocsHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_OPEN,
                    opopen = CreateOpenExistingArguments(ClientId, owner, sequence, shareAccess, shareDeny, "notes.txt"),
                },
                cancellationToken).ConfigureAwait(false);
            OPEN4resok? resok = result.resarray?.Length > 1 ? result.resarray[1].opopen?.resok4 : null;
            if (StatusOf(result) != nfsstat4.NFS4_OK || resok?.stateid is null)
            {
                AdvanceAfterError(_OpenOwnerSequence, owner, sequence, StatusOf(result));
                return new ClusterStateOpenOutcome(StatusOf(result), null);
            }

            _OpenOwnerSequence[owner] = sequence + 1U;
            LastOpenFlags = resok.rflags;
            stateid4 stateId = resok.stateid;
            if ((resok.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0U)
            {
                COMPOUND4res confirmResult = await SendAsync(
                    "open-confirm",
                    CreatePutFileHandleArgop(Node.NotesHandle),
                    new nfs_argop4
                    {
                        argop = nfs_opnum4.OP_OPEN_CONFIRM,
                        opopen_confirm = new OPEN_CONFIRM4args
                        {
                            open_stateid = stateId,
                            seqid = CreateSequenceId(sequence + 1U),
                        },
                    },
                    cancellationToken).ConfigureAwait(false);
                stateId = confirmResult.resarray?[1].opopen_confirm?.resok4?.open_stateid
                    ?? throw new InvalidOperationException("OPEN_CONFIRM failed with " + StatusOf(confirmResult) + ".");
                _OpenOwnerSequence[owner] = sequence + 2U;
            }

            return new ClusterStateOpenOutcome(nfsstat4.NFS4_OK, stateId);
        }

        internal async Task<ClusterStateOpenOutcome> ReclaimOpenAsync(string owner, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            uint sequence = GetOpenSequence(owner);
            COMPOUND4res result = await SendAsync(
                "open-reclaim",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_OPEN,
                    opopen = CreateReclaimOpenArguments(ClientId, owner, sequence, shareAccess, shareDeny),
                },
                cancellationToken).ConfigureAwait(false);
            stateid4? stateId = result.resarray?.Length > 1 ? result.resarray[1].opopen?.resok4?.stateid : null;
            AdvanceAfterError(_OpenOwnerSequence, owner, sequence, StatusOf(result));
            return new ClusterStateOpenOutcome(StatusOf(result), StatusOf(result) == nfsstat4.NFS4_OK ? stateId : null);
        }

        internal async Task<ClusterStateLockOutcome> LockAsync(
            string openOwner,
            stateid4 openStateId,
            string lockOwner,
            nfs_lock_type4 lockType,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken,
            bool reclaim = false,
            uint newLockOwnerSequence = 1U)
        {
            LOCK4args arguments;
            if (_LockOwnerSequence.TryGetValue(lockOwner, out uint lockSequence) && _LockStateIds.TryGetValue(lockOwner, out stateid4? lockStateId))
            {
                arguments = CreateLockExistingArguments(lockStateId, lockSequence, lockType, offset, length, reclaim);
            }
            else
            {
                arguments = CreateLockFromOpenArguments(openStateId, GetOpenSequence(openOwner), ClientId, lockOwner, newLockOwnerSequence, lockType, offset, length, reclaim);
            }

            COMPOUND4res result = await SendAsync(
                "lock",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4 { argop = nfs_opnum4.OP_LOCK, oplock = arguments },
                cancellationToken).ConfigureAwait(false);
            LOCK4res? lockResult = result.resarray?.Length > 1 ? result.resarray[1].oplock : null;
            if (StatusOf(result) == nfsstat4.NFS4_OK && lockResult?.resok4?.lock_stateid is stateid4 grantedStateId)
            {
                if (!arguments.locker!.new_lock_owner)
                {
                    _LockOwnerSequence[lockOwner] = lockSequence + 1U;
                }
                else
                {
                    _OpenOwnerSequence[openOwner] = GetOpenSequence(openOwner) + 1U;
                    _LockOwnerSequence[lockOwner] = newLockOwnerSequence + 1U;
                }

                _LockStateIds[lockOwner] = grantedStateId;
                return new ClusterStateLockOutcome(nfsstat4.NFS4_OK, grantedStateId, null);
            }

            if (arguments.locker!.new_lock_owner)
            {
                AdvanceAfterError(_OpenOwnerSequence, openOwner, GetOpenSequence(openOwner), StatusOf(result));
            }
            else
            {
                AdvanceAfterError(_LockOwnerSequence, lockOwner, lockSequence, StatusOf(result));
            }

            return new ClusterStateLockOutcome(StatusOf(result), null, lockResult?.denied);
        }

        internal async Task<ClusterStateLockOutcome> LockTestAsync(string lockOwner, nfs_lock_type4 lockType, ulong offset, ulong length, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                "lockt",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4 { argop = nfs_opnum4.OP_LOCKT, oplockt = CreateLockTestArguments(ClientId, lockOwner, lockType, offset, length) },
                cancellationToken).ConfigureAwait(false);
            LOCKT4res? testResult = result.resarray?.Length > 1 ? result.resarray[1].oplockt : null;
            return new ClusterStateLockOutcome(StatusOf(result), null, testResult?.denied);
        }

        internal async Task<nfsstat4> UnlockAsync(string lockOwner, nfs_lock_type4 lockType, ulong offset, ulong length, CancellationToken cancellationToken)
        {
            stateid4 lockStateId = _LockStateIds[lockOwner];
            uint lockSequence = _LockOwnerSequence[lockOwner];
            COMPOUND4res result = await SendAsync(
                "locku",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4 { argop = nfs_opnum4.OP_LOCKU, oplocku = CreateUnlockArguments(lockStateId, lockSequence, lockType, offset, length) },
                cancellationToken).ConfigureAwait(false);
            if (StatusOf(result) == nfsstat4.NFS4_OK)
            {
                _LockOwnerSequence[lockOwner] = lockSequence + 1U;
                _LockStateIds[lockOwner] = result.resarray![1].oplocku!.lock_stateid!;
            }
            else
            {
                AdvanceAfterError(_LockOwnerSequence, lockOwner, lockSequence, StatusOf(result));
            }

            return StatusOf(result);
        }

        internal async Task<nfsstat4> CloseAsync(string owner, stateid4 openStateId, CancellationToken cancellationToken)
        {
            uint sequence = GetOpenSequence(owner);
            COMPOUND4res result = await SendAsync(
                "close",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_CLOSE,
                    opclose = new CLOSE4args { seqid = CreateSequenceId(sequence), open_stateid = openStateId },
                },
                cancellationToken).ConfigureAwait(false);
            if (StatusOf(result) == nfsstat4.NFS4_OK)
            {
                _OpenOwnerSequence[owner] = sequence + 1U;
            }
            else
            {
                AdvanceAfterError(_OpenOwnerSequence, owner, sequence, StatusOf(result));
            }

            return StatusOf(result);
        }

        internal async Task<ClusterStateOpenOutcome> DowngradeAsync(string owner, stateid4 openStateId, uint shareAccess, uint shareDeny, CancellationToken cancellationToken)
        {
            uint sequence = GetOpenSequence(owner);
            COMPOUND4res result = await SendAsync(
                "open-downgrade",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_OPEN_DOWNGRADE,
                    opopen_downgrade = new OPEN_DOWNGRADE4args
                    {
                        open_stateid = openStateId,
                        seqid = CreateSequenceId(sequence),
                        share_access = shareAccess,
                        share_deny = shareDeny,
                    },
                },
                cancellationToken).ConfigureAwait(false);
            if (StatusOf(result) != nfsstat4.NFS4_OK)
            {
                AdvanceAfterError(_OpenOwnerSequence, owner, sequence, StatusOf(result));
                return new ClusterStateOpenOutcome(StatusOf(result), null);
            }

            _OpenOwnerSequence[owner] = sequence + 1U;
            return new ClusterStateOpenOutcome(nfsstat4.NFS4_OK, result.resarray![1].opopen_downgrade!.resok4!.open_stateid);
        }

        internal static stateid4 AnonymousStateId => new stateid4 { seqid = 0U, other = new byte[12] };

        internal async Task<nfsstat4> ReadAsync(stateid4 stateId, ulong offset, uint count, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                "read",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args { stateid = stateId, offset = new offset4 { Value = offset }, count = new count4 { Value = count } },
                },
                cancellationToken).ConfigureAwait(false);
            return StatusOf(result);
        }

        internal async Task<nfsstat4> WriteAsync(stateid4 stateId, ulong offset, byte[] data, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                "write",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_WRITE,
                    opwrite = new WRITE4args { stateid = stateId, offset = new offset4 { Value = offset }, stable = stable_how4.FILE_SYNC4, data = data },
                },
                cancellationToken).ConfigureAwait(false);
            return StatusOf(result);
        }

        internal async Task<nfsstat4> SetSizeAsync(stateid4 stateId, ulong size, CancellationToken cancellationToken)
        {
            byte[] value = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(value, size);
            COMPOUND4res result = await SendAsync(
                "setattr-size",
                CreatePutFileHandleArgop(Node.NotesHandle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_SETATTR,
                    opsetattr = new SETATTR4args
                    {
                        stateid = stateId,
                        obj_attributes = new fattr4
                        {
                            attrmask = new bitmap4 { Value = new uint[] { 1U << (int)Nfs40Constants.FATTR4_SIZE } },
                            attr_vals = new attrlist4 { Value = value },
                        },
                    },
                },
                cancellationToken).ConfigureAwait(false);
            return StatusOf(result);
        }

        // RFC 7530 section 9.1.7: the client advances the seqid after every reply except the listed errors.
        private static void AdvanceAfterError(Dictionary<string, uint> sequences, string owner, uint usedSequence, nfsstat4 status)
        {
            switch (status)
            {
                case nfsstat4.NFS4ERR_STALE_CLIENTID:
                case nfsstat4.NFS4ERR_STALE_STATEID:
                case nfsstat4.NFS4ERR_BAD_STATEID:
                case nfsstat4.NFS4ERR_BAD_SEQID:
                case nfsstat4.NFS4ERR_BADXDR:
                case nfsstat4.NFS4ERR_RESOURCE:
                case nfsstat4.NFS4ERR_NOFILEHANDLE:
                case nfsstat4.NFS4ERR_MOVED:
                    return;
                default:
                    sequences[owner] = usedSequence + 1U;
                    return;
            }
        }

        private static nfsstat4 StatusOf(COMPOUND4res result)
        {
            return result.status ?? nfsstat4.NFS4ERR_SERVERFAULT;
        }

        private uint GetOpenSequence(string owner)
        {
            return _OpenOwnerSequence.TryGetValue(owner, out uint sequence) ? sequence : 1U;
        }

        private async Task<COMPOUND4res> SendAsync(string tag, nfs_argop4 operation, CancellationToken cancellationToken)
        {
            return ReadCompoundReply(
                await Node.Service.DispatchAsync(
                    CreateCompoundCall((uint)Interlocked.Increment(ref _NextXid), tag, 0U, new[] { operation }),
                    cancellationToken).ConfigureAwait(false));
        }

        private async Task<COMPOUND4res> SendAsync(string tag, nfs_argop4 first, nfs_argop4 second, CancellationToken cancellationToken)
        {
            return ReadCompoundReply(
                await Node.Service.DispatchAsync(
                    CreateCompoundCall((uint)Interlocked.Increment(ref _NextXid), tag, 0U, new[] { first, second }),
                    cancellationToken).ConfigureAwait(false));
        }
    }
}
