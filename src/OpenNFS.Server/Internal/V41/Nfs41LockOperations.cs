namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// LOCK, LOCKT and LOCKU (RFC 8881 Sections 18.10 to 18.12). Byte-range locks are tracked in the server's
    /// own POSIX-style table; when the host provides INfsLocking each grant and release is mirrored to it, so
    /// locks taken through other protocols conflict with NFSv4.1 locks.
    /// </summary>
    internal sealed class Nfs41LockOperations
    {
        private readonly Nfs41OperationServices _Services;

        internal Nfs41LockOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        /// <summary>
        /// Validates a lock range and returns its exclusive end (RFC 8881 18.10.3): a zero length, or a length
        /// other than NFS4_UINT64_MAX whose end passes NFS4_UINT64_MAX, is NFS4ERR_INVAL.
        /// </summary>
        internal static nfsstat4 TryGetRangeEnd(ulong offset, ulong length, out ulong end)
        {
            end = 0UL;
            if (length == 0UL)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (length == ulong.MaxValue)
            {
                end = ulong.MaxValue;
                return nfsstat4.NFS4_OK;
            }

            if (offset > ulong.MaxValue - length)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            end = offset + length;
            return nfsstat4.NFS4_OK;
        }

        internal async Task<nfs_resop4> LockAsync(LOCK4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, null, null);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_NOFILEHANDLE, null, null);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockResult(typeStatus, null, null);
            }

            if (arguments?.locktype is null || arguments.offset is null || arguments.length is null || arguments.locker is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_BADXDR, null, null);
            }

            nfsstat4 rangeStatus = TryGetRangeEnd(arguments.offset.Value, arguments.length.Value, out ulong end);
            if (rangeStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockResult(rangeStatus, null, null);
            }

            bool exclusive = arguments.locktype.Value == nfs_lock_type4.WRITE_LT || arguments.locktype.Value == nfs_lock_type4.WRITEW_LT;
            Nfs41OpenStateRecord? openState = null;
            Nfs41LockStateRecord? lockState = null;
            byte[]? newOwner = null;
            if (arguments.locker.new_lock_owner)
            {
                open_to_lock_owner4? openOwner = arguments.locker.open_owner;
                if (openOwner?.lock_owner?.Value?.owner is null)
                {
                    return CreateLockResult(nfsstat4.NFS4ERR_BADXDR, null, null);
                }

                stateid4? effective = environment.ResolveStateIdArgument(openOwner.open_stateid);
                if (effective is null)
                {
                    return CreateLockResult(nfsstat4.NFS4ERR_BAD_STATEID, null, null);
                }

                Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, current.FileKey, false, true, false, false);
                if (lookup.Status != nfsstat4.NFS4_OK || lookup.State is not Nfs41OpenStateRecord resolvedOpen)
                {
                    return CreateLockResult(lookup.Status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : lookup.Status, null, null);
                }

                openState = resolvedOpen;
                newOwner = openOwner.lock_owner.Value.owner;
            }
            else
            {
                stateid4? effective = environment.ResolveStateIdArgument(arguments.locker.lock_owner?.lock_stateid);
                if (effective is null)
                {
                    return CreateLockResult(nfsstat4.NFS4ERR_BAD_STATEID, null, null);
                }

                Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, current.FileKey, false, false, true, false);
                if (lookup.Status != nfsstat4.NFS4_OK || lookup.State is not Nfs41LockStateRecord resolvedLock)
                {
                    return CreateLockResult(lookup.Status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : lookup.Status, null, null);
                }

                lockState = resolvedLock;
            }

            await _Services.State.RefreshGraceAsync(cancellationToken).ConfigureAwait(false);
            nfsstat4 graceStatus = arguments.reclaim
                ? await _Services.State.CheckReclaimAsync(client, false, lockState?.Owner.Owner ?? newOwner!, current, 0U, 0U, cancellationToken).ConfigureAwait(false)
                : _Services.State.CheckLockingAllowed(client);
            if (graceStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockResult(graceStatus, null, null);
            }

            Nfs41LockOutcome outcome = _Services.State.Lock(
                client,
                openState,
                lockState,
                newOwner,
                arguments.offset.Value,
                end,
                exclusive,
                out Nfs41LockStateRecord? granted,
                out List<Nfs41ByteRangeLock>? previous);
            if (outcome.Status != nfsstat4.NFS4_OK || granted is null || outcome.StateId is null)
            {
                // RFC 8881 8.4.3: a reclaim that conflicts with a lock already granted is NFS4ERR_RECLAIM_CONFLICT.
                nfsstat4 lockStatus = arguments.reclaim && outcome.Status == nfsstat4.NFS4ERR_DENIED ? nfsstat4.NFS4ERR_RECLAIM_CONFLICT : outcome.Status;
                return CreateLockResult(lockStatus, null, lockStatus == nfsstat4.NFS4ERR_DENIED ? CreateDenied(outcome.Conflict) : null);
            }

            if (_Services.Host.HasLocking)
            {
                NfsLockResponse hostResponse;
                try
                {
                    await _Services.State.WaitForRevocationAsync(cancellationToken).ConfigureAwait(false);
                    hostResponse = await _Services.Host.ProcessLockAsync(
                        NfsLockOperation.Lock,
                        current.Target,
                        CreateHostOwner(client.ClientId, granted.Owner.Owner),
                        new NfsLockRange(arguments.offset.Value, arguments.length.Value),
                        exclusive,
                        arguments.reclaim,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    _Services.State.RevertLock(granted, previous!);
                    return CreateLockResult(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE), null, null);
                }

                if (hostResponse.Disposition != NfsLockDisposition.Granted)
                {
                    _Services.State.RevertLock(granted, previous!);
                    nfsstat4 hostStatus = MapDisposition(hostResponse.Disposition);
                    if (arguments.reclaim && hostStatus == nfsstat4.NFS4ERR_DENIED)
                    {
                        // The host or another instance (through the state store) holds a conflicting lock (RFC 8881 8.4.3).
                        return CreateLockResult(nfsstat4.NFS4ERR_RECLAIM_CONFLICT, null, null);
                    }

                    LOCK4denied? denied = hostStatus == nfsstat4.NFS4ERR_DENIED
                        ? CreateDenied(hostResponse.Conflict, arguments.offset.Value, arguments.length.Value, exclusive)
                        : null;
                    return CreateLockResult(hostStatus, null, denied);
                }
            }

            if (_Services.State.IsRevoked(granted))
            {
                // Revoked while the host was asked: give the host's lock back.
                await ReleaseHostLocksAsync(
                    new[] { new Nfs41HostLockRelease(current.Target, client.ClientId, granted.Owner.Owner, arguments.offset.Value, arguments.length.Value, exclusive) },
                    cancellationToken).ConfigureAwait(false);
                return CreateLockResult(nfsstat4.NFS4ERR_ADMIN_REVOKED, null, null);
            }

            environment.State.SetCurrentStateId(outcome.StateId);
            return CreateLockResult(nfsstat4.NFS4_OK, outcome.StateId, null);
        }

        internal async Task<nfs_resop4> TestLockAsync(LOCKT4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return CreateTestResult(nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, null);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return CreateTestResult(nfsstat4.NFS4ERR_NOFILEHANDLE, null);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return CreateTestResult(typeStatus, null);
            }

            if (arguments?.locktype is null || arguments.offset is null || arguments.length is null || arguments.owner?.Value?.owner is null)
            {
                return CreateTestResult(nfsstat4.NFS4ERR_BADXDR, null);
            }

            nfsstat4 rangeStatus = TryGetRangeEnd(arguments.offset.Value, arguments.length.Value, out ulong end);
            if (rangeStatus != nfsstat4.NFS4_OK)
            {
                return CreateTestResult(rangeStatus, null);
            }

            await _Services.State.RefreshGraceAsync(environment.CancellationToken).ConfigureAwait(false);
            if (_Services.State.IsGracePeriodActive())
            {
                return CreateTestResult(nfsstat4.NFS4ERR_GRACE, null);
            }

            bool exclusive = arguments.locktype.Value == nfs_lock_type4.WRITE_LT || arguments.locktype.Value == nfs_lock_type4.WRITEW_LT;
            byte[] owner = arguments.owner.Value.owner;
            Nfs41LockConflictInfo? conflict = _Services.State.TestLock(client, current.FileKey, owner, arguments.offset.Value, end, exclusive);
            if (conflict is not null)
            {
                return CreateTestResult(nfsstat4.NFS4ERR_DENIED, CreateDenied(conflict));
            }

            if (_Services.Host.HasLocking)
            {
                NfsLockResponse hostResponse;
                try
                {
                    hostResponse = await _Services.Host.ProcessLockAsync(
                        NfsLockOperation.Test,
                        current.Target,
                        CreateHostOwner(client.ClientId, owner),
                        new NfsLockRange(arguments.offset.Value, arguments.length.Value),
                        exclusive,
                        reclaim: false,
                        environment.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    return CreateTestResult(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE), null);
                }

                if (hostResponse.Disposition == NfsLockDisposition.Denied)
                {
                    return CreateTestResult(
                        nfsstat4.NFS4ERR_DENIED,
                        CreateDenied(hostResponse.Conflict, arguments.offset.Value, arguments.length.Value, exclusive));
                }
            }

            return CreateTestResult(nfsstat4.NFS4_OK, null);
        }

        internal async Task<nfs_resop4> UnlockAsync(LOCKU4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return CreateUnlockResult(nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, null);
            }

            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return CreateUnlockResult(nfsstat4.NFS4ERR_NOFILEHANDLE, null);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return CreateUnlockResult(typeStatus, null);
            }

            if (arguments?.locktype is null || arguments.offset is null || arguments.length is null)
            {
                return CreateUnlockResult(nfsstat4.NFS4ERR_BADXDR, null);
            }

            nfsstat4 rangeStatus = TryGetRangeEnd(arguments.offset.Value, arguments.length.Value, out ulong end);
            if (rangeStatus != nfsstat4.NFS4_OK)
            {
                return CreateUnlockResult(rangeStatus, null);
            }

            stateid4? effective = environment.ResolveStateIdArgument(arguments.lock_stateid);
            if (effective is null)
            {
                return CreateUnlockResult(nfsstat4.NFS4ERR_BAD_STATEID, null);
            }

            Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, current.FileKey, false, false, true, false);
            if (lookup.Status != nfsstat4.NFS4_OK || lookup.State is not Nfs41LockStateRecord lockState)
            {
                return CreateUnlockResult(lookup.Status == nfsstat4.NFS4_OK ? nfsstat4.NFS4ERR_BAD_STATEID : lookup.Status, null);
            }

            Nfs41LockOutcome outcome = _Services.State.Unlock(lockState, arguments.offset.Value, end);
            if (_Services.Host.HasLocking)
            {
                try
                {
                    await _Services.Host.ProcessLockAsync(
                        NfsLockOperation.Unlock,
                        current.Target,
                        CreateHostOwner(client.ClientId, lockState.Owner.Owner),
                        new NfsLockRange(arguments.offset.Value, arguments.length.Value),
                        exclusive: false,
                        reclaim: false,
                        environment.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    return CreateUnlockResult(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE), null);
                }
            }

            environment.State.SetCurrentStateId(outcome.StateId!);
            return CreateUnlockResult(nfsstat4.NFS4_OK, outcome.StateId);
        }

        internal async Task ReleaseHostLocksAsync(IReadOnlyList<Nfs41HostLockRelease> releases, CancellationToken cancellationToken)
        {
            if (!_Services.Host.HasLocking)
            {
                return;
            }

            for (int index = 0; index < releases.Count; index++)
            {
                Nfs41HostLockRelease release = releases[index];
                try
                {
                    await _Services.Host.ProcessLockAsync(
                        NfsLockOperation.Unlock,
                        release.Target,
                        CreateHostOwner(release.ClientId, release.Owner),
                        new NfsLockRange(release.Offset, release.Length),
                        release.Exclusive,
                        reclaim: false,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    // A host that already forgot the lock has nothing left to release.
                }
            }
        }

        internal static NfsLockOwner CreateHostOwner(ulong clientId, byte[] owner)
        {
            byte[] handle = new byte[8 + owner.Length];
            BinaryPrimitives.WriteUInt64BigEndian(handle.AsSpan(0, 8), clientId);
            owner.CopyTo(handle.AsSpan(8));
            // The caller name also forms the store client key of locks taken through the host lock path, so it matches
            // the client record the state manager writes to the shared state store.
            return new NfsLockOwner(Nfs41StateStoreBridge.CreateCallerName(clientId), handle, processId: 0);
        }

        private static nfsstat4 MapDisposition(NfsLockDisposition disposition)
        {
            return disposition switch
            {
                NfsLockDisposition.Granted => nfsstat4.NFS4_OK,
                NfsLockDisposition.Denied => nfsstat4.NFS4ERR_DENIED,
                // RFC 8881 15.2: NFS4ERR_RESOURCE is not an NFSv4.1 error, and 18.10 lists no NFS4ERR_NOSPC for LOCK.
                NfsLockDisposition.DeniedNoLocks => nfsstat4.NFS4ERR_DELAY,
                NfsLockDisposition.Blocked => nfsstat4.NFS4ERR_DENIED,
                NfsLockDisposition.DeniedGracePeriod => nfsstat4.NFS4ERR_GRACE,
                NfsLockDisposition.ReadOnlyFileSystem => nfsstat4.NFS4ERR_ROFS,
                NfsLockDisposition.StaleFileHandle => nfsstat4.NFS4ERR_STALE,
                NfsLockDisposition.FileTooLarge => nfsstat4.NFS4ERR_FBIG,
                _ => nfsstat4.NFS4ERR_SERVERFAULT,
            };
        }

        private static LOCK4denied? CreateDenied(Nfs41LockConflictInfo? conflict)
        {
            if (conflict is null)
            {
                return null;
            }

            return new LOCK4denied
            {
                offset = new offset4 { Value = conflict.Offset },
                length = new length4 { Value = conflict.Length },
                locktype = conflict.Exclusive ? nfs_lock_type4.WRITE_LT : nfs_lock_type4.READ_LT,
                owner = new lock_owner4
                {
                    Value = new state_owner4 { clientid = new clientid4 { Value = conflict.ClientId }, owner = NfsLockHolderDescription.Shorten(conflict.Owner) },
                },
            };
        }

        private static LOCK4denied CreateDenied(NfsLockConflict? conflict, ulong offset, ulong length, bool exclusive)
        {
            // RFC 8881 18.10.4: without exact conflict details, echo the requested range.
            ulong clientId = 0UL;
            byte[] owner = Array.Empty<byte>();
            if (conflict is not null)
            {
                (clientId, owner) = NfsLockHolderDescription.Create(conflict.Owner);
                owner = NfsLockHolderDescription.Shorten(owner);
                offset = conflict.Range.Offset;
                length = conflict.Range.Length;
                exclusive = conflict.Exclusive;
            }

            return new LOCK4denied
            {
                offset = new offset4 { Value = offset },
                length = new length4 { Value = length },
                locktype = exclusive ? nfs_lock_type4.WRITE_LT : nfs_lock_type4.READ_LT,
                owner = new lock_owner4 { Value = new state_owner4 { clientid = new clientid4 { Value = clientId }, owner = owner } },
            };
        }

        private static nfs_resop4 CreateLockResult(nfsstat4 status, stateid4? stateId, LOCK4denied? denied)
        {
            LOCK4res result = new LOCK4res { status = status };
            if (status == nfsstat4.NFS4_OK)
            {
                result.resok4 = new LOCK4resok { lock_stateid = stateId };
            }
            else if (status == nfsstat4.NFS4ERR_DENIED)
            {
                result.denied = denied ?? CreateDenied(null, 0UL, 0UL, false);
            }

            return new nfs_resop4 { resop = nfs_opnum4.OP_LOCK, oplock = result };
        }

        private static nfs_resop4 CreateTestResult(nfsstat4 status, LOCK4denied? denied)
        {
            LOCKT4res result = new LOCKT4res { status = status };
            if (status == nfsstat4.NFS4ERR_DENIED)
            {
                result.denied = denied ?? CreateDenied(null, 0UL, 0UL, false);
            }

            return new nfs_resop4 { resop = nfs_opnum4.OP_LOCKT, oplockt = result };
        }

        private static nfs_resop4 CreateUnlockResult(nfsstat4 status, stateid4? stateId)
        {
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_LOCKU,
                oplocku = new LOCKU4res { status = status, lock_stateid = status == nfsstat4.NFS4_OK ? stateId : null },
            };
        }
    }
}
