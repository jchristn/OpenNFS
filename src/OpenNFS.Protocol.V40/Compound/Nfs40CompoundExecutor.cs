namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.HostStatus;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Protocol.V40.State;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    internal sealed partial class Nfs40CompoundExecutor : INfsRevocableState
    {
        private const string MinorVersionName = "0";
        private const int MaximumOpenNameLockAttempts = 3;

        private readonly OpenNfsServer _server;
        private readonly Nfs40StateManager _stateManager;
        private readonly OpenNFS.Protocol.V40.Callbacks.Nfs40DelegationService _delegations;
        private readonly Nfs40CompoundSeqidReplay _seqidReplay;
        private readonly Nfs40WriteStateTracker _writeState;
        private readonly Dictionary<string, Nfs40RetainedObject> _retainedObjects = new Dictionary<string, Nfs40RetainedObject>(StringComparer.Ordinal);
        private readonly SemaphoreSlim _retainedObjectsGate = new SemaphoreSlim(1, 1);
        private long _observedOpenStateRemovalGeneration;

        /// <summary>
        /// Gets the lease of this listener's clients in whole seconds, at least one.
        /// </summary>
        internal uint LeaseSeconds => (uint)Math.Max(1.0, Math.Floor(_stateManager.LeaseWindow.TotalSeconds));

        internal Nfs40CompoundExecutor(OpenNfsServer server)
            : this(server, leaseWindow: null, gracePeriodDuration: null, utcNow: null)
        {
        }

        internal Nfs40CompoundExecutor(
            OpenNfsServer server,
            TimeSpan? leaseWindow,
            TimeSpan? gracePeriodDuration,
            Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
            _stateManager = new Nfs40StateManager(leaseWindow ?? server.Settings.Nfs40LeaseTime, gracePeriodDuration, utcNow, server.Settings.State);
            server.Settings.RemovedFiles?.Register(_stateManager);
            _delegations = new OpenNFS.Protocol.V40.Callbacks.Nfs40DelegationService(server, _stateManager);
            server.RevocableStates.Register(this);
            _seqidReplay = new Nfs40CompoundSeqidReplay(_stateManager);
            _writeState = Nfs40WriteStateTracker.ForServer(server);
        }

        internal bool IsGracePeriodActive()
        {
            return _stateManager.IsGracePeriodActive();
        }

        internal Nfs40StateManager StateManager => _stateManager;

        internal int RetainedObjectCount
        {
            get
            {
                _retainedObjectsGate.Wait();
                try
                {
                    return _retainedObjects.Count;
                }
                finally
                {
                    _retainedObjectsGate.Release();
                }
            }
        }

        /// <summary>
        /// Reaps expired clients and releases what they held (host locks, retained objects, removed files) even when no
        /// request arrives, so the state of a client that went away is freed one lease after it last renewed
        /// (RFC 7530 Section 9.6.3). Runs from <see cref="Nfs40LeaseSweeper"/> and from tests.
        /// </summary>
        internal async Task SweepExpiredStateAsync(CancellationToken cancellationToken)
        {
            _stateManager.ExpireLeases();
            await ReleaseHeldElsewhereAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes what the state manager let go to the state store and the host, and releases files kept for it.
        /// </summary>
        private async Task ReleaseHeldElsewhereAsync(CancellationToken cancellationToken)
        {
            await ReleaseExpiredLocksAsync(cancellationToken).ConfigureAwait(false);
            await ReleaseUnreferencedObjectsAsync(cancellationToken).ConfigureAwait(false);
            if (_server.Settings.RemovedFiles is not null)
            {
                await _server.Settings.RemovedFiles.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        async Task<NfsStateRevocationResult> INfsRevocableState.RevokeAsync(NfsStateRevocation revocation, CancellationToken cancellationToken)
        {
            await _stateManager.RevocationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                NfsStateRevocationResult result = _stateManager.Revoke(revocation, out IReadOnlyList<Nfs40ExpiredLockCleanup> releases);
                if (result.Any)
                {
                    try
                    {
                        await ReleaseHeldElsewhereAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        // The client has lost the locks by now, so nothing may keep them from being released.
                        await ReleaseHostLocksAsync(releases, CancellationToken.None).ConfigureAwait(false);
                    }
                }

                return result;
            }
            finally
            {
                _stateManager.RevocationGate.Release();
            }
        }

        internal void SimulateRecovery()
        {
            _stateManager.SimulateRecovery();
        }

        private async Task ReleaseExpiredLocksAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<Nfs40DelegationRecallInfo> remoteRecalls =
                await _stateManager.FlushStoreAsync(cancellationToken).ConfigureAwait(false);
            await _delegations.StartRecallsAsync(remoteRecalls, NfsDelegationRecallReason.RemoteConflict, cancellationToken).ConfigureAwait(false);

            await ReleaseHostLocksAsync(_stateManager.DrainExpiredLockCleanups(), cancellationToken).ConfigureAwait(false);
        }

        private async Task ReleaseHostLocksAsync(IReadOnlyList<Nfs40ExpiredLockCleanup> expiredLockCleanups, CancellationToken cancellationToken)
        {
            if (expiredLockCleanups.Count == 0 || _server.Capabilities.ProtocolLocking is null)
            {
                return;
            }

            // Lease-expiry cleanup runs on behalf of the expired client, not the caller whose compound triggered it.
            using NfsCallerContextScopeHandle suppressedCaller = NfsCallerContextScope.Suppress();

            for (int index = 0; index < expiredLockCleanups.Count; index++)
            {
                Nfs40ExpiredLockCleanup cleanup = expiredLockCleanups[index];
                NfsLockRequest unlockRequest = CreateHostLockRequest(
                    NfsLockOperation.Unlock,
                    cleanup.Target,
                    cleanup.ClientId,
                    cleanup.OwnerBytes,
                    cleanup.Offset,
                    cleanup.Length,
                    cleanup.Exclusive,
                    block: false,
                    reclaim: false,
                    cancellationToken);
                _ = await _server.Capabilities.ProtocolLocking!.ProcessLockAsync(unlockRequest).ConfigureAwait(false);
            }
        }

        internal Task<COMPOUND4res> ExecuteAsync(COMPOUND4args arguments, CancellationToken cancellationToken)
        {
            return ExecuteAsync(arguments, null, nfsstat4.NFS4_OK, cancellationToken);
        }

        internal async Task<COMPOUND4res> ExecuteAsync(
            COMPOUND4args arguments,
            nfs_resop4? decodeFailure,
            nfsstat4 decodeFailureStatus,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            cancellationToken.ThrowIfCancellationRequested();

            await ReleaseExpiredLocksAsync(cancellationToken).ConfigureAwait(false);
            if (_server.Settings.RemovedFiles is not null)
            {
                await _server.Settings.RemovedFiles.ApplyMovesOfOtherInstancesAsync(cancellationToken).ConfigureAwait(false);
            }

            if (arguments.minorversion != 0U)
            {
                return new COMPOUND4res
                {
                    status = nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH,
                    tag = CreateResponseTag(arguments.tag),
                    resarray = Array.Empty<nfs_resop4>(),
                };
            }

            nfs_argop4[] operations = arguments.argarray ?? Array.Empty<nfs_argop4>();
            List<nfs_resop4> results = new List<nfs_resop4>(operations.Length);
            Nfs40CompoundState state = new Nfs40CompoundState();
            nfsstat4 overallStatus = nfsstat4.NFS4_OK;

            for (int index = 0; index < operations.Length; index++)
            {
                int operationNumber = (int)(operations[index].argop ?? nfs_opnum4.OP_ILLEGAL);
                long operationStartTimestamp = Stopwatch.GetTimestamp();
                Activity? operationActivity = OpenNfsServerInstrumentation.StartCompoundOperation(MinorVersionName, operationNumber);
                Nfs40CompoundOperationResult operationResult;
                try
                {
                    nfs_argop4 operation = operations[index];
                    operationResult = await _seqidReplay.ExecuteAsync(
                        operation,
                        state,
                        () => ExecuteOperationForHostAsync(operation, state, cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    OpenNfsServerInstrumentation.FailCompoundOperation(operationActivity, operationStartTimestamp, MinorVersionName, operationNumber, exception);
                    throw;
                }

                OpenNfsServerInstrumentation.EndCompoundOperation(operationActivity, operationStartTimestamp, MinorVersionName, operationNumber, (int)operationResult.Status);
                RememberConnectionClient(state);
                await ReleaseExpiredLocksAsync(cancellationToken).ConfigureAwait(false);
                results.Add(operationResult.ResponseOperation);

                if (operationResult.Status != nfsstat4.NFS4_OK)
                {
                    overallStatus = operationResult.Status;
                    break;
                }
            }

            if (overallStatus == nfsstat4.NFS4_OK && decodeFailure is not null)
            {
                // RFC 7530 Section 15.2.4: the operation that could not be decoded ends the COMPOUND with its error.
                results.Add(decodeFailure);
                overallStatus = decodeFailureStatus;
            }

            await ReleaseUnreferencedObjectsAsync(cancellationToken).ConfigureAwait(false);
            if (_server.Settings.RemovedFiles is not null)
            {
                await _server.Settings.RemovedFiles.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
            }

            return new COMPOUND4res
            {
                status = overallStatus,
                tag = CreateResponseTag(arguments.tag),
                resarray = results.ToArray(),
            };
        }

        private async Task RetainOpenedObjectAsync(
            string fileKey,
            Nfs40CompoundResolvedHandle openedHandle,
            CancellationToken cancellationToken)
        {
            if (_server.Settings.InstrumentedObjectIdentity is null)
            {
                return;
            }

            await _retainedObjectsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_retainedObjects.ContainsKey(fileKey))
                {
                    return;
                }

                Nfs40RetainedObject retained = new Nfs40RetainedObject(
                    openedHandle.Target.ExportPath,
                    openedHandle.Target.SourcePath,
                    NfsObjectIdentitySupport.ResolveIdentity(openedHandle.Target, openedHandle.PathInfo));
                await _server.Settings.InstrumentedObjectIdentity.RetainObjectAsync(
                    new NfsObjectReferenceRequest(
                        retained.ExportPath,
                        retained.SourcePath,
                        retained.Identity,
                        cancellationToken)).ConfigureAwait(false);
                _retainedObjects.Add(fileKey, retained);
            }
            finally
            {
                _retainedObjectsGate.Release();
            }
        }

        private async Task ReleaseUnreferencedObjectsAsync(CancellationToken cancellationToken)
        {
            if (_server.Settings.InstrumentedObjectIdentity is null)
            {
                return;
            }

            long generation = _stateManager.OpenStateRemovalGeneration;
            if (generation == Interlocked.Read(ref _observedOpenStateRemovalGeneration))
            {
                return;
            }

            // Releasing a reference follows CLOSE or lease expiry; it is not an action of the current caller.
            using NfsCallerContextScopeHandle suppressedCaller = NfsCallerContextScope.Suppress();
            await _retainedObjectsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Interlocked.Exchange(ref _observedOpenStateRemovalGeneration, generation);
                List<string> releasedKeys = new List<string>();
                foreach (KeyValuePair<string, Nfs40RetainedObject> retained in _retainedObjects)
                {
                    if (!_stateManager.HasOpenStateForFile(retained.Key))
                    {
                        releasedKeys.Add(retained.Key);
                    }
                }

                for (int index = 0; index < releasedKeys.Count; index++)
                {
                    Nfs40RetainedObject released = _retainedObjects[releasedKeys[index]];
                    _retainedObjects.Remove(releasedKeys[index]);
                    await _server.Settings.InstrumentedObjectIdentity.ReleaseObjectAsync(
                        new NfsObjectReferenceRequest(
                            released.ExportPath,
                            released.SourcePath,
                            released.Identity,
                            cancellationToken)).ConfigureAwait(false);
                }
            }
            finally
            {
                _retainedObjectsGate.Release();
            }
        }

        private static uint CreateAccessMask(NfsPathKind pathKind)
        {
            return pathKind switch
            {
                NfsPathKind.Directory => (uint)(
                    Nfs40Constants.ACCESS4_READ
                    | Nfs40Constants.ACCESS4_LOOKUP
                    | Nfs40Constants.ACCESS4_MODIFY
                    | Nfs40Constants.ACCESS4_EXTEND
                    | Nfs40Constants.ACCESS4_DELETE),
                // RFC 7530 16.1.4: ACCESS4_LOOKUP and ACCESS4_DELETE have meaning only for a directory.
                NfsPathKind.File => (uint)(
                    Nfs40Constants.ACCESS4_READ
                    | Nfs40Constants.ACCESS4_MODIFY
                    | Nfs40Constants.ACCESS4_EXTEND
                    | Nfs40Constants.ACCESS4_EXECUTE),
                NfsPathKind.SymbolicLink => (uint)Nfs40Constants.ACCESS4_READ,
                // A special file (the only Other objects that get this far) is read and written like a file, not executed.
                NfsPathKind.Other => (uint)(
                    Nfs40Constants.ACCESS4_READ
                    | Nfs40Constants.ACCESS4_MODIFY
                    | Nfs40Constants.ACCESS4_EXTEND),
                _ => 0U,
            };
        }

        private static utf8str_cs CreateResponseTag(utf8str_cs? requestTag)
        {
            byte[] tagBytes = requestTag?.Value?.Value?.AsSpan().ToArray() ?? Array.Empty<byte>();
            return new utf8str_cs
            {
                Value = new utf8string
                {
                    Value = tagBytes,
                },
            };
        }

        private static Nfs40CompoundOperationResult CreateAccessResult(nfsstat4 status, ACCESS4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_ACCESS,
                    opaccess = new ACCESS4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateCreateResult(nfsstat4 status, CREATE4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_CREATE,
                    opcreate = new CREATE4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateCommitResult(
            nfsstat4 status,
            COMMIT4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_COMMIT,
                    opcommit = new COMMIT4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateDelegationPurgeResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_DELEGPURGE,
                    opdelegpurge = new DELEGPURGE4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateCloseResult(nfsstat4 status, stateid4? stateId = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_CLOSE,
                    opclose = new CLOSE4res
                    {
                        status = status,
                        open_stateid = status == nfsstat4.NFS4_OK ? stateId : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateNotVerifyResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_NVERIFY,
                    opnverify = new NVERIFY4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateOpenAttributeResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_OPENATTR,
                    opopenattr = new OPENATTR4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateGetAttrResult(nfsstat4 status, fattr4? attributes = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_GETATTR,
                    opgetattr = new GETATTR4res
                    {
                        status = status,
                        resok4 = status == nfsstat4.NFS4_OK
                            ? new GETATTR4resok
                            {
                                obj_attributes = attributes,
                            }
                            : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateGetFileHandleResult(
            nfsstat4 status,
            Nfs40CompoundResolvedHandle? resolvedHandle = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_GETFH,
                    opgetfh = new GETFH4res
                    {
                        status = status,
                        resok4 = status == nfsstat4.NFS4_OK && resolvedHandle is not null
                            ? new GETFH4resok
                            {
                                @object = new nfs_fh4
                                {
                                    Value = resolvedHandle.FileHandle.ToArray(),
                                },
                            }
                            : null,
                    },
                });
        }

        private static nfsstat4 MapAttributeMutationException(Exception exception)
        {
            return exception switch
            {
                NfsTryAgainLaterException => nfsstat4.NFS4ERR_DELAY,
                NfsNotPermittedException => nfsstat4.NFS4ERR_PERM,
                UnauthorizedAccessException => nfsstat4.NFS4ERR_ACCESS,
                System.IO.FileNotFoundException => nfsstat4.NFS4ERR_STALE,
                System.IO.DirectoryNotFoundException => nfsstat4.NFS4ERR_STALE,
                System.IO.IOException => nfsstat4.NFS4ERR_IO,
                NotSupportedException => nfsstat4.NFS4ERR_NOTSUPP,
                OverflowException => nfsstat4.NFS4ERR_FBIG,
                ArgumentException => nfsstat4.NFS4ERR_INVAL,
                _ => nfsstat4.NFS4ERR_SERVERFAULT,
            };
        }

        private static Nfs40CompoundOperationResult CreateSetAttrResult(nfsstat4 status, bitmap4? attributesSet = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SETATTR,
                    opsetattr = new SETATTR4res
                    {
                        status = status,
                        attrsset = attributesSet ?? Nfs40MutationSupport.CreateEmptyAttributeSet(),
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateIllegalOperationResult()
        {
            return new Nfs40CompoundOperationResult(
                nfsstat4.NFS4ERR_OP_ILLEGAL,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_ILLEGAL,
                    opillegal = new ILLEGAL4res
                    {
                        status = nfsstat4.NFS4ERR_OP_ILLEGAL,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLinkResult(nfsstat4 status, LINK4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LINK,
                    oplink = new LINK4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLockResult(
            nfsstat4 status,
            LOCK4resok? successPayload = null,
            LOCK4denied? deniedPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LOCK,
                    oplock = new LOCK4res
                    {
                        status = status,
                        resok4 = status == nfsstat4.NFS4_OK ? successPayload : null,
                        denied = status == nfsstat4.NFS4ERR_DENIED ? deniedPayload : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLockTestResult(
            nfsstat4 status,
            LOCK4denied? deniedPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LOCKT,
                    oplockt = new LOCKT4res
                    {
                        status = status,
                        denied = status == nfsstat4.NFS4ERR_DENIED ? deniedPayload : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLockUnlockResult(
            nfsstat4 status,
            stateid4? stateId = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LOCKU,
                    oplocku = new LOCKU4res
                    {
                        status = status,
                        lock_stateid = status == nfsstat4.NFS4_OK ? stateId : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateOpenConfirmResult(
            nfsstat4 status,
            OPEN_CONFIRM4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_OPEN_CONFIRM,
                    opopen_confirm = new OPEN_CONFIRM4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateOpenDowngradeResult(
            nfsstat4 status,
            OPEN_DOWNGRADE4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_OPEN_DOWNGRADE,
                    opopen_downgrade = new OPEN_DOWNGRADE4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateOpenResult(nfsstat4 status, OPEN4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_OPEN,
                    opopen = new OPEN4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateDelegationReturnResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_DELEGRETURN,
                    opdelegreturn = new DELEGRETURN4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLookupParentResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LOOKUPP,
                    oplookupp = new LOOKUPP4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateLookupResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_LOOKUP,
                    oplookup = new LOOKUP4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreatePutFileHandleResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_PUTFH,
                    opputfh = new PUTFH4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreatePutPublicFileHandleResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_PUTPUBFH,
                    opputpubfh = new PUTPUBFH4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreatePutRootFileHandleResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_PUTROOTFH,
                    opputrootfh = new PUTROOTFH4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateReleaseLockOwnerResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_RELEASE_LOCKOWNER,
                    oprelease_lockowner = new RELEASE_LOCKOWNER4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateReadDirectoryResult(
            nfsstat4 status,
            READDIR4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_READDIR,
                    opreaddir = new READDIR4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateReadLinkResult(
            nfsstat4 status,
            READLINK4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_READLINK,
                    opreadlink = new READLINK4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateReadResult(nfsstat4 status, READ4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_READ,
                    opread = new READ4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateRenewResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_RENEW,
                    oprenew = new RENEW4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateRemoveResult(nfsstat4 status, REMOVE4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_REMOVE,
                    opremove = new REMOVE4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateRenameResult(nfsstat4 status, RENAME4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_RENAME,
                    oprename = new RENAME4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateRestoreFileHandleResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_RESTOREFH,
                    oprestorefh = new RESTOREFH4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateSaveFileHandleResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SAVEFH,
                    opsavefh = new SAVEFH4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateSecurityInfoResult(
            nfsstat4 status,
            SECINFO4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SECINFO,
                    opsecinfo = new SECINFO4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateSetClientIdConfirmResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                    opsetclientid_confirm = new SETCLIENTID_CONFIRM4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateSetClientIdResult(
            nfsstat4 status,
            SETCLIENTID4resok? successPayload = null,
            clientaddr4? clientUsing = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_SETCLIENTID,
                    opsetclientid = new SETCLIENTID4res
                    {
                        status = status,
                        resok4 = successPayload,
                        client_using = status == nfsstat4.NFS4ERR_CLID_INUSE
                            ? clientUsing ?? new clientaddr4 { r_netid = string.Empty, r_addr = string.Empty }
                            : null,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateVerifyResult(nfsstat4 status)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_VERIFY,
                    opverify = new VERIFY4res
                    {
                        status = status,
                    },
                });
        }

        private static Nfs40CompoundOperationResult CreateWriteResult(
            nfsstat4 status,
            WRITE4resok? successPayload = null)
        {
            return new Nfs40CompoundOperationResult(
                status,
                new nfs_resop4
                {
                    resop = nfs_opnum4.OP_WRITE,
                    opwrite = new WRITE4res
                    {
                        status = status,
                        resok4 = successPayload,
                    },
                });
        }

        /// <summary>
        /// Executes one operation and answers with a status when a host exception escapes it, or with the status the exception
        /// names (try again later, not permitted) when the operation mapped it to another.
        /// </summary>
        private async Task<Nfs40CompoundOperationResult> ExecuteOperationForHostAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            using HostStatusScope hostStatus = HostStatusScope.Enter();
            nfsstat4 mapped;
            Nfs40CompoundOperationResult? result = null;
            try
            {
                result = await ExecuteOperationAsync(operation, state, cancellationToken).ConfigureAwait(false);
                mapped = result.Status;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // A host failure that escaped the operation's own mapping still answers the operation (RFC 7530 Section 13.1),
                // as in NFSv4.1; without this the client got the RPC error SYSTEM_ERR for the whole COMPOUND.
                mapped = MapAttributeMutationException(exception);
            }

            nfsstat4 resolved = hostStatus.Resolve(
                mapped,
                nfsstat4.NFS4_OK,
                nfsstat4.NFS4ERR_DELAY,
                nfsstat4.NFS4ERR_PERM,
                new[] { nfsstat4.NFS4ERR_ACCESS });
            return result is not null && resolved == mapped
                ? result
                : new Nfs40CompoundOperationResult(resolved, Nfs40ResultFactory.CreateStatus(operation.argop ?? nfs_opnum4.OP_ILLEGAL, resolved));
        }

        private async Task<Nfs40CompoundOperationResult> ExecuteOperationAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            nfs_opnum4? operationNumber = operation.argop;
            if (!operationNumber.HasValue)
            {
                return CreateIllegalOperationResult();
            }

            nfsstat4 precheck = PrecheckOperation(operation, state);
            if (precheck != nfsstat4.NFS4_OK)
            {
                return new Nfs40CompoundOperationResult(precheck, Nfs40ResultFactory.CreateStatus(operationNumber.Value, precheck));
            }

            if (await ModifiesReadOnlyExportAsync(operation, state, cancellationToken).ConfigureAwait(false))
            {
                // RFC 7530 13.1.4.13: a modifying operation on an export the host exported read-only is
                // NFS4ERR_ROFS.
                return new Nfs40CompoundOperationResult(
                    nfsstat4.NFS4ERR_ROFS,
                    Nfs40ResultFactory.CreateStatus(operationNumber.Value, nfsstat4.NFS4ERR_ROFS));
            }

            switch (operationNumber.Value)
            {
                case nfs_opnum4.OP_ACCESS:
                    return await RestrictAccessOnReadOnlyExportAsync(
                        await HandleAccessAsync(operation, state, cancellationToken).ConfigureAwait(false),
                        state,
                        cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_CLOSE:
                    return HandleClose(operation, state);

                case nfs_opnum4.OP_CREATE:
                    return await HandleCreateAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_COMMIT:
                    return await HandleCommitAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_DELEGPURGE:
                    return HandleDelegationPurge(operation);

                case nfs_opnum4.OP_DELEGRETURN:
                    return await HandleDelegationReturnAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_GETATTR:
                    return await HandleGetAttributesAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_GETFH:
                    return HandleGetFileHandle(state);

                case nfs_opnum4.OP_LINK:
                    return await HandleLinkAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_LOCK:
                    return await HandleLockAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_LOCKT:
                    return await HandleLockTestAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_LOCKU:
                    return await HandleLockUnlockAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_LOOKUP:
                    return await HandleLookupAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_LOOKUPP:
                    return await HandleLookupParentAsync(state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_NVERIFY:
                    return await HandleVerifyAsync(
                        operation.opnverify?.obj_attributes,
                        state,
                        expectMatch: false,
                        cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_OPEN:
                    return await HandleOpenAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_OPENATTR:
                    return await HandleOpenAttributeAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_OPEN_CONFIRM:
                    return HandleOpenConfirm(operation, state);

                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    return HandleOpenDowngrade(operation, state);

                case nfs_opnum4.OP_PUTFH:
                    return await HandlePutFileHandleAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_PUTPUBFH:
                    return await HandlePutPublicFileHandleAsync(state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_PUTROOTFH:
                    return await HandlePutRootFileHandleAsync(state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_READ:
                    return await HandleReadAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_READDIR:
                    try
                    {
                        return await HandleReadDirectoryAsync(operation, state, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Nfs40AttributeEncodingException exception)
                    {
                        // An entry's requested attributes could not be encoded: the operation fails with that status
                        // instead of the exception escaping as SYSTEM_ERR.
                        return CreateReadDirectoryResult(exception.Status);
                    }

                case nfs_opnum4.OP_READLINK:
                    return await HandleReadLinkAsync(state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_REMOVE:
                    return await HandleRemoveAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_RENAME:
                    return await HandleRenameAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_RENEW:
                    state.LastClientId = operation.oprenew?.clientid?.Value ?? state.LastClientId;
                    return HandleRenew(operation);

                case nfs_opnum4.OP_RESTOREFH:
                    return HandleRestoreFileHandle(state);

                case nfs_opnum4.OP_SAVEFH:
                    return HandleSaveFileHandle(state);

                case nfs_opnum4.OP_SECINFO:
                    return await HandleSecurityInfoAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_SETATTR:
                    return await HandleSetAttributesAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_SETCLIENTID:
                    return HandleSetClientId(operation);

                case nfs_opnum4.OP_SETCLIENTID_CONFIRM:
                    return await HandleSetClientIdConfirmAsync(operation, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_VERIFY:
                    return await HandleVerifyAsync(
                        operation.opverify?.obj_attributes,
                        state,
                        expectMatch: true,
                        cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_WRITE:
                    return await HandleWriteAsync(operation, state, cancellationToken).ConfigureAwait(false);

                case nfs_opnum4.OP_RELEASE_LOCKOWNER:
                    return HandleReleaseLockOwner(operation);

                default:
                    return CreateIllegalOperationResult();
            }
        }

        private async Task<Nfs40CompoundOperationResult> HandleAccessAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            ACCESS4args? arguments = operation.opaccess;
            if (arguments is null)
            {
                return CreateAccessResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateAccessResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateAccessResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedHandle.PathInfo))
            {
                return CreateAccessResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            // RFC 7530 16.1.4: supported holds only rights the client asked for.
            uint supported = CreateAccessMask(refreshedHandle.PathInfo.Kind) & arguments.access;
            NfsAccessRights granted = await OpenNFS.Server.Internal.NfsHostExtensionCalls.GetGrantedRightsAsync(
                _server.Settings,
                refreshedHandle.Target.SourcePath,
                refreshedHandle.PathInfo.Kind,
                (NfsAccessRights)supported,
                NfsAccessCheckReason.Access,
                cancellationToken).ConfigureAwait(false);
            return CreateAccessResult(
                nfsstat4.NFS4_OK,
                new ACCESS4resok
                {
                    supported = supported,
                    access = (uint)granted,
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleCreateAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            CREATE4args? arguments = operation.opcreate;
            nfs_ftype4? requestedType = arguments?.objtype?.type;
            if (arguments is null || !requestedType.HasValue)
            {
                return CreateCreateResult(nfsstat4.NFS4ERR_BADXDR);
            }

            createtype4 objectType = arguments.objtype!;

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateCreateResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedDirectory, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedDirectory is null)
            {
                return CreateCreateResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedDirectory.PathInfo))
            {
                return CreateCreateResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (refreshedDirectory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateCreateResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.objname, out string entryName, out nfsstat4 nameStatus))
            {
                return CreateCreateResult(nameStatus);
            }

            Nfs40SetAttributeUpdate? createAttributes = null;
            if (HasRequestedAttributes(arguments.createattrs)
                && !Nfs40AttributeEncoder.TryReadSettableAttributes(
                    arguments.createattrs,
                    includeIdentityAttributes: _server.Capabilities.IdMapper is not null,
                    includeAclAttributes: _server.Capabilities.Acls is not null,
                    includeMutationAttributes: _server.Capabilities.AttributeMutation is not null,
                    out createAttributes,
                    out nfsstat4 createAttributesStatus))
            {
                // RFC 7530 16.4.4: a read-only attribute in createattrs is NFS4ERR_INVAL, an unsupported one
                // NFS4ERR_ATTRNOTSUPP.
                return CreateCreateResult(createAttributesStatus);
            }

            NfsPathInfo beforeDirectoryPathInfo = refreshedDirectory.PathInfo;
            Nfs40CompoundResolvedHandle? createdHandle = null;

            switch (requestedType.Value)
            {
                case nfs_ftype4.NF4DIR:
                    try
                    {
                        NfsCreatePathResponse createDirectoryResponse =
                            await _server.Settings.InstrumentedFileSystem.CreatePathAsync(
                                new NfsCreatePathRequest(
                                    refreshedDirectory.Target.SourcePath,
                                    entryName,
                                    NfsPathKind.Directory,
                                    failIfExists: true,
                                    cancellationToken)).ConfigureAwait(false);

                        if (!createDirectoryResponse.CreatedNew)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_EXIST);
                        }

                        if (!createDirectoryResponse.PathInfo.Exists)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
                        }

                        if (IsUnsupportedObject(createDirectoryResponse.PathInfo))
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_NOTSUPP);
                        }

                        if (createDirectoryResponse.PathInfo.Kind != NfsPathKind.Directory)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
                        }

                        createdHandle = await CreateResolvedHandleAsync(
                            new NfsFileHandleTarget(
                                refreshedDirectory.Target.ExportPath,
                                createDirectoryResponse.PathInfo.Path,
                                createDirectoryResponse.PathInfo.Identity),
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (
                        exception is UnauthorizedAccessException
                        || exception is IOException
                        || exception is NotSupportedException
                        || exception is DirectoryNotFoundException
                        || exception is FileNotFoundException
                        || exception is PathTooLongException
                        || exception is ArgumentException)
                    {
                        return CreateCreateResult(Nfs40MutationSupport.MapCreateException(exception));
                    }

                    break;

                case nfs_ftype4.NF4LNK:
                    if (!Nfs40MutationSupport.TryReadLinkTarget(objectType.linkdata, out string targetPath, out nfsstat4 linkStatus))
                    {
                        return CreateCreateResult(linkStatus);
                    }

                    try
                    {
                        NfsCreateSymbolicLinkResponse createLinkResponse =
                            await _server.Settings.InstrumentedFileSystem.CreateSymbolicLinkAsync(
                                new NfsCreateSymbolicLinkRequest(
                                    refreshedDirectory.Target.SourcePath,
                                    entryName,
                                    targetPath,
                                    failIfExists: true,
                                    cancellationToken)).ConfigureAwait(false);

                        if (!createLinkResponse.CreatedNew)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_EXIST);
                        }

                        if (!createLinkResponse.PathInfo.Exists)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
                        }

                        if (IsUnsupportedObject(createLinkResponse.PathInfo))
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_NOTSUPP);
                        }

                        if (createLinkResponse.PathInfo.Kind != NfsPathKind.SymbolicLink)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
                        }

                        createdHandle = await CreateResolvedHandleAsync(
                            new NfsFileHandleTarget(
                                refreshedDirectory.Target.ExportPath,
                                createLinkResponse.PathInfo.Path,
                                createLinkResponse.PathInfo.Identity),
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (
                        exception is UnauthorizedAccessException
                        || exception is IOException
                        || exception is NotSupportedException
                        || exception is DirectoryNotFoundException
                        || exception is FileNotFoundException
                        || exception is PathTooLongException
                        || exception is ArgumentException)
                    {
                        return CreateCreateResult(Nfs40MutationSupport.MapCreateException(exception));
                    }

                    break;

                case nfs_ftype4.NF4FIFO:
                case nfs_ftype4.NF4SOCK:
                case nfs_ftype4.NF4CHR:
                case nfs_ftype4.NF4BLK:
                    NfsSpecialFileKind specialFileKind = MapSpecialFileKind(requestedType.Value);
                    INfsSpecialFiles? specialFiles = _server.Settings.SpecialFiles;
                    if (specialFiles is null)
                    {
                        // RFC 7530 13.1.4.1 and 16.4.4: a type the server does not support is NFS4ERR_BADTYPE.
                        return CreateCreateResult(nfsstat4.NFS4ERR_BADTYPE);
                    }

                    try
                    {
                        NfsCreatePathResponse createSpecialResponse =
                            await OpenNFS.Server.Internal.NfsHostExtensionCalls.CreateSpecialFileAsync(
                                specialFiles,
                                new NfsCreateSpecialFileRequest(
                                    refreshedDirectory.Target.SourcePath,
                                    entryName,
                                    specialFileKind,
                                    objectType.devdata?.specdata1 ?? 0U,
                                    objectType.devdata?.specdata2 ?? 0U,
                                    cancellationToken)).ConfigureAwait(false);

                        if (!createSpecialResponse.CreatedNew)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_EXIST);
                        }

                        if (createSpecialResponse.PathInfo.SpecialFileKind != specialFileKind)
                        {
                            return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
                        }

                        createdHandle = await CreateResolvedHandleAsync(
                            new NfsFileHandleTarget(
                                refreshedDirectory.Target.ExportPath,
                                createSpecialResponse.PathInfo.Path,
                                createSpecialResponse.PathInfo.Identity),
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (NotSupportedException)
                    {
                        // The host cannot create this type, for example a device without the privilege to do so.
                        return CreateCreateResult(nfsstat4.NFS4ERR_BADTYPE);
                    }
                    catch (Exception exception) when (
                        exception is UnauthorizedAccessException
                        || exception is IOException
                        || exception is DirectoryNotFoundException
                        || exception is FileNotFoundException
                        || exception is PathTooLongException
                        || exception is ArgumentException)
                    {
                        return CreateCreateResult(Nfs40MutationSupport.MapCreateException(exception));
                    }

                    break;

                case nfs_ftype4.NF4REG:
                case nfs_ftype4.NF4ATTRDIR:
                case nfs_ftype4.NF4NAMEDATTR:
                    return CreateCreateResult(nfsstat4.NFS4ERR_BADTYPE);

                default:
                    // RFC 7530 13.1.4.1: an undefined type is NFS4ERR_BADTYPE.
                    return CreateCreateResult(nfsstat4.NFS4ERR_BADTYPE);
            }

            if (createdHandle is null)
            {
                return CreateCreateResult(nfsstat4.NFS4ERR_SERVERFAULT);
            }

            int[] appliedAttributeIds = Array.Empty<int>();
            if (createAttributes is not null)
            {
                // RFC 7530 16.4.4: createattrs are set on the new object and attrset reports the ones that were. The
                // mode of a symbolic link is not set: the host would follow the link.
                Nfs40SetAttributeUpdate objectAttributes = createdHandle.PathInfo.Kind == NfsPathKind.SymbolicLink
                    ? new Nfs40SetAttributeUpdate(
                        createAttributes.HasAclUpdate ? createAttributes.AclEntries : null,
                        createAttributes.Owner,
                        createAttributes.OwnerGroup,
                        null,
                        null,
                        null,
                        null)
                    : createAttributes;
                (nfsstat4 attributeStatus, int[] attributeIds) =
                    await ApplyCreateAttributesAsync(createdHandle, objectAttributes, existingFile: false, cancellationToken).ConfigureAwait(false);
                if (attributeStatus != nfsstat4.NFS4_OK)
                {
                    return CreateCreateResult(attributeStatus);
                }

                appliedAttributeIds = attributeIds;
            }

            NfsPathInfo afterDirectoryPathInfo =
                await GetPathInfoAsync(refreshedDirectory.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            state.SetCurrentHandle(createdHandle);
            return CreateCreateResult(
                nfsstat4.NFS4_OK,
                new CREATE4resok
                {
                    cinfo = Nfs40MutationSupport.CreateChangeInfo(beforeDirectoryPathInfo, afterDirectoryPathInfo),
                    attrset = appliedAttributeIds.Length == 0
                        ? Nfs40MutationSupport.CreateEmptyAttributeSet()
                        : Nfs40AttributeEncoder.CreateBitmap(appliedAttributeIds),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleGetAttributesAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            GETATTR4args? arguments = operation.opgetattr;
            if (arguments is null)
            {
                return CreateGetAttrResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateGetAttrResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateGetAttrResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedHandle.PathInfo))
            {
                return CreateGetAttrResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            // RFC 7530 10.4.3 and 18.7.4 of RFC 8881: size and change of a file another client holds a write delegation for
            // come from that client (CB_GETATTR), or GETATTR waits for the delegation to be returned.
            NfsPathInfo? delegatedPathInfo = await ApplyWriteDelegationAttributesAsync(refreshedHandle, arguments.attr_request, state, cancellationToken).ConfigureAwait(false);
            if (delegatedPathInfo is null)
            {
                return CreateGetAttrResult(nfsstat4.NFS4ERR_DELAY);
            }

            if (!ReferenceEquals(delegatedPathInfo, refreshedHandle.PathInfo))
            {
                refreshedHandle = new Nfs40CompoundResolvedHandle(refreshedHandle.FileHandle, refreshedHandle.Target, delegatedPathInfo);
            }

            TryCreateAttributesResult attributeResult =
                await Nfs40AttributeEncoder.TryCreateAttributesAsync(
                    _server,
                    refreshedHandle,
                    arguments.attr_request,
                    cancellationToken).ConfigureAwait(false);
            if (attributeResult.Attributes is null)
            {
                return CreateGetAttrResult(attributeResult.ErrorStatus);
            }

            return CreateGetAttrResult(nfsstat4.NFS4_OK, attributeResult.Attributes);
        }

        private Nfs40CompoundOperationResult HandleGetFileHandle(Nfs40CompoundState state)
        {
            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateGetFileHandleResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            return CreateGetFileHandleResult(nfsstat4.NFS4_OK, currentHandle);
        }

        private async Task<Nfs40CompoundOperationResult> HandleSecurityInfoAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            SECINFO4args? arguments = operation.opsecinfo;
            if (arguments is null)
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateSecurityInfoResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.Directory)
            {
                // RFC 7530 13.2 lists NFS4ERR_NOTDIR for SECINFO on a non-directory, and neither NFS4ERR_SYMLINK nor
                // NFS4ERR_NOTSUPP.
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!Nfs40MutationSupport.TryReadComponent(
                arguments.name,
                out string entryName,
                out nfsstat4 entryNameStatus))
            {
                return CreateSecurityInfoResult(entryNameStatus);
            }

            NfsPathInfo childPathInfo;
            try
            {
                childPathInfo =
                    await LookupChildPathInfoAsync(
                        refreshedHandle.Target,
                        entryName,
                        cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOENT);
            }
            catch (DirectoryNotFoundException)
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOENT);
            }

            if (!childPathInfo.Exists)
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOENT);
            }

            if (IsUnsupportedObject(childPathInfo))
            {
                return CreateSecurityInfoResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            // Recorded so an RPCSEC_GSS context created next on this connection can have its keys chosen per export.
            NfsCallerContextScope.Current?.Connection?.NoteSecurityExport(refreshedHandle.Target.ExportPath);
            return CreateSecurityInfoResult(
                nfsstat4.NFS4_OK,
                new SECINFO4resok
                {
                    Value = CreateSupportedSecurityInfos(),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleSetAttributesAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            SETATTR4args? arguments = operation.opsetattr;
            if (arguments?.stateid is null || arguments.obj_attributes is null)
            {
                return CreateSetAttrResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateSetAttrResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateSetAttrResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedHandle.PathInfo))
            {
                return CreateSetAttrResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (!Nfs40AttributeEncoder.TryReadSettableAttributes(
                arguments.obj_attributes,
                includeIdentityAttributes: _server.Capabilities.IdMapper is not null,
                includeAclAttributes: _server.Capabilities.Acls is not null,
                includeMutationAttributes: _server.Capabilities.AttributeMutation is not null,
                out Nfs40SetAttributeUpdate? update,
                out nfsstat4 decodeStatus))
            {
                return CreateSetAttrResult(decodeStatus);
            }

            if (update!.Size.HasValue && refreshedHandle.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateSetAttrResult(
                    refreshedHandle.PathInfo.Kind == NfsPathKind.Directory
                        ? nfsstat4.NFS4ERR_ISDIR
                        : nfsstat4.NFS4ERR_INVAL);
            }

            // RFC 7530 10.4.4 and 16.32.4: a SETATTR by a client other than the holder recalls the delegation and does not
            // change an attribute until it is returned or revoked. The stateid names the requesting client when it is not
            // a special stateid.
            if (refreshedHandle.PathInfo.Kind == NfsPathKind.File)
            {
                state.LastClientId = _stateManager.GetStateIdClient(arguments.stateid);
                if (await RecallConflictingDelegationsAsync(BuildOpenFileKey(refreshedHandle), refreshedHandle.Target, arguments.stateid, false, NfsDelegationRecallReason.SetAttributes, cancellationToken).ConfigureAwait(false))
                {
                    return CreateSetAttrResult(nfsstat4.NFS4ERR_DELAY);
                }
            }

            if (update.Size.HasValue)
            {
                // RFC 7530 9.1.4.5, 9.1.6 and 16.32.4: a SETATTR that sets the size has the stateid checks of a WRITE.
                // RFC 7530 9.6.2: during grace a conflict with state that may still be reclaimed is NFS4ERR_GRACE, which
                // comes before the NFS4ERR_LOCKED of a share reservation in effect.
                nfsstat4 sizeStateStatus = _stateManager.ValidateIoState(arguments.stateid, BuildOpenFileKey(refreshedHandle), write: true);
                if (sizeStateStatus != nfsstat4.NFS4_OK && sizeStateStatus != nfsstat4.NFS4ERR_LOCKED)
                {
                    return CreateSetAttrResult(sizeStateStatus);
                }

                nfsstat4 graceStatus = await _stateManager.CheckGraceIoAsync(
                    arguments.stateid, BuildOpenFileKey(refreshedHandle), NfsStateIoKind.Write, Math.Min(update.Size.Value, refreshedHandle.PathInfo.Length), 0UL, cancellationToken).ConfigureAwait(false);
                if (graceStatus != nfsstat4.NFS4_OK || sizeStateStatus != nfsstat4.NFS4_OK)
                {
                    return CreateSetAttrResult(graceStatus != nfsstat4.NFS4_OK ? graceStatus : sizeStateStatus);
                }
            }

            List<int> updatedAttributeIds = new List<int>();
            if (update.HasAttributeMutation)
            {
                try
                {
                    await _server.Capabilities.TrackedAttributeMutation!.SetAttributesAsync(
                        new NfsSetAttributesRequest(
                            refreshedHandle.Target.SourcePath,
                            refreshedHandle.PathInfo.Kind,
                            size: update.Size,
                            mode: update.Mode,
                            accessTimeUtc: update.AccessTimeUtc,
                            modificationTimeUtc: update.ModificationTimeUtc,
                            cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    return CreateSetAttrResult(MapAttributeMutationException(exception));
                }

                if (update.Size.HasValue)
                {
                    updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_SIZE);
                }

                if (update.Mode.HasValue)
                {
                    updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_MODE);
                }

                if (update.AccessTimeUtc.HasValue)
                {
                    updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_TIME_ACCESS_SET);
                }

                if (update.ModificationTimeUtc.HasValue)
                {
                    updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_TIME_MODIFY_SET);
                }
            }

            try
            {
                if (update!.HasAclUpdate)
                {
                    await _server.Capabilities.TrackedAcls!.SetAclAsync(
                        new NfsSetAclRequest(
                            refreshedHandle.Target.SourcePath,
                            refreshedHandle.PathInfo.Kind,
                            update.AclEntries,
                            cancellationToken)).ConfigureAwait(false);
                    updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_ACL);
                }

                if (update.HasIdentityUpdate)
                {
                    NfsSetIdentityResponse identityResponse =
                        await _server.Capabilities.TrackedIdMapper!.SetIdentityAsync(
                            new NfsSetIdentityRequest(
                                refreshedHandle.Target.SourcePath,
                                refreshedHandle.PathInfo.Kind,
                                update.Owner,
                                update.OwnerGroup,
                                cancellationToken)).ConfigureAwait(false);

                    if (update.Owner is not null)
                    {
                        updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_OWNER);
                    }

                    if (update.OwnerGroup is not null)
                    {
                        updatedAttributeIds.Add((int)Nfs40Constants.FATTR4_OWNER_GROUP);
                    }

                    if (string.IsNullOrWhiteSpace(identityResponse.Owner) || string.IsNullOrWhiteSpace(identityResponse.OwnerGroup))
                    {
                        return CreateSetAttrResult(nfsstat4.NFS4ERR_SERVERFAULT);
                    }
                }
            }
            catch (Exception exception)
            {
                return CreateSetAttrResult(
                    update!.HasIdentityUpdate && !update.HasAclUpdate
                        ? Nfs40MutationSupport.MapIdentityException(exception)
                        : update.HasAclUpdate && !update.HasIdentityUpdate
                            ? Nfs40MutationSupport.MapAclException(exception)
                            : Nfs40MutationSupport.MapCreateException(exception));
            }

            return CreateSetAttrResult(
                nfsstat4.NFS4_OK,
                Nfs40AttributeEncoder.CreateBitmap(updatedAttributeIds.ToArray()));
        }

        private async Task<Nfs40CompoundOperationResult> HandleLinkAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            LINK4args? arguments = operation.oplink;
            if (arguments is null)
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetSavedHandle(out Nfs40CompoundResolvedHandle? savedHandle)
                || !state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedSource, nfsstat4 sourceRefreshStatus) =
                await TryRefreshResolvedHandleAsync(savedHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedSource is null)
            {
                return CreateLinkResult(sourceRefreshStatus);
            }

            (Nfs40CompoundResolvedHandle? refreshedDirectory, nfsstat4 directoryRefreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedDirectory is null)
            {
                return CreateLinkResult(directoryRefreshStatus);
            }

            if (refreshedSource.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_ISDIR);
            }

            // RFC 7530 16.9: LINK gives any object but a directory another name, a symbolic link included.
            if (refreshedSource.PathInfo.Kind != NfsPathKind.File
                && refreshedSource.PathInfo.Kind != NfsPathKind.SymbolicLink
                && !refreshedSource.PathInfo.SpecialFileKind.HasValue)
            {
                return CreateLinkResult(
                    IsUnsupportedObject(refreshedSource.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            if (IsUnsupportedObject(refreshedDirectory.PathInfo))
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (refreshedDirectory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!string.Equals(
                refreshedSource.Target.ExportPath,
                refreshedDirectory.Target.ExportPath,
                StringComparison.Ordinal))
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_XDEV);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.newname, out string entryName, out nfsstat4 nameStatus))
            {
                return CreateLinkResult(nameStatus);
            }

            NfsPathInfo existingChildPathInfo =
                await LookupChildPathInfoAsync(refreshedDirectory.Target, entryName, cancellationToken).ConfigureAwait(false);
            if (existingChildPathInfo.Exists)
            {
                return CreateLinkResult(
                    IsUnsupportedObject(existingChildPathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_EXIST);
            }

            // The numlinks attribute of the file changes, which a delegation holder may have cached (RFC 8881 18.9.4).
            if (refreshedSource.PathInfo.Kind == NfsPathKind.File
                && await RecallConflictingDelegationsAsync(BuildOpenFileKey(refreshedSource), refreshedSource.Target, null, false, NfsDelegationRecallReason.Link, cancellationToken).ConfigureAwait(false))
            {
                return CreateLinkResult(nfsstat4.NFS4ERR_DELAY);
            }

            NfsPathInfo beforeDirectoryPathInfo = refreshedDirectory.PathInfo;

            try
            {
                NfsCreateHardLinkResponse createResponse =
                    await _server.Settings.InstrumentedFileSystem.CreateHardLinkAsync(
                        new NfsCreateHardLinkRequest(
                            refreshedSource.Target.SourcePath,
                            refreshedDirectory.Target.SourcePath,
                            entryName,
                            cancellationToken)).ConfigureAwait(false);

                if (!createResponse.SourcePathInfo.Exists || !createResponse.LinkPathInfo.Exists)
                {
                    return CreateLinkResult(nfsstat4.NFS4ERR_SERVERFAULT);
                }

                if (createResponse.LinkPathInfo.Kind != refreshedSource.PathInfo.Kind)
                {
                    return CreateLinkResult(
                        IsUnsupportedObject(createResponse.SourcePathInfo)
                        || IsUnsupportedObject(createResponse.LinkPathInfo)
                            ? nfsstat4.NFS4ERR_NOTSUPP
                            : nfsstat4.NFS4ERR_SERVERFAULT);
                }
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException
                || exception is IOException
                || exception is NotSupportedException
                || exception is DirectoryNotFoundException
                || exception is FileNotFoundException
                || exception is PathTooLongException)
            {
                return CreateLinkResult(Nfs40MutationSupport.MapHardLinkException(exception));
            }

            NfsPathInfo afterDirectoryPathInfo =
                await GetPathInfoAsync(refreshedDirectory.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            state.SetCurrentHandle(
                new Nfs40CompoundResolvedHandle(
                    refreshedDirectory.FileHandle,
                    refreshedDirectory.Target,
                    afterDirectoryPathInfo));

            return CreateLinkResult(
                nfsstat4.NFS4_OK,
                new LINK4resok
                {
                    cinfo = Nfs40MutationSupport.CreateChangeInfo(beforeDirectoryPathInfo, afterDirectoryPathInfo),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleLockAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            LOCK4args? arguments = operation.oplock;
            if (arguments is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLockResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (_server.Capabilities.ProtocolLocking is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateLockResult(refreshStatus);
            }

            nfsstat4 handleStatus = ValidateLockableFile(refreshedHandle.PathInfo);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockResult(handleStatus);
            }

            if (!TryMapLockType(arguments.locktype, out nfs_lock_type4 protocolLockType, out bool exclusive, out bool block, out nfsstat4 typeStatus))
            {
                return CreateLockResult(typeStatus);
            }

            if (arguments.offset is null || arguments.length is null || arguments.locker is null)
            {
                return CreateLockResult(nfsstat4.NFS4ERR_BADXDR);
            }

            string fileKey = BuildOpenFileKey(refreshedHandle);
            Nfs40LockPreparationResult preparation;
            if (arguments.locker.new_lock_owner)
            {
                open_to_lock_owner4? openOwner = arguments.locker.open_owner;
                if (openOwner?.lock_owner?.clientid is null || openOwner.lock_owner.owner is null)
                {
                    return CreateLockResult(nfsstat4.NFS4ERR_BADXDR);
                }

                preparation = await _stateManager.PrepareLockFromOpenAsync(
                    openOwner.open_stateid,
                    openOwner.open_seqid,
                    openOwner.lock_owner.clientid,
                    openOwner.lock_owner.owner,
                    openOwner.lock_seqid,
                    fileKey,
                    arguments.reclaim,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                exist_lock_owner4? existingOwner = arguments.locker.lock_owner;
                if (existingOwner is null)
                {
                    return CreateLockResult(nfsstat4.NFS4ERR_BADXDR);
                }

                preparation = await _stateManager.PrepareLockAsync(
                    existingOwner.lock_stateid,
                    existingOwner.lock_seqid,
                    fileKey,
                    arguments.reclaim,
                    cancellationToken).ConfigureAwait(false);
            }

            if (preparation.Status != nfsstat4.NFS4_OK || preparation.PendingOperation is null)
            {
                return CreateLockResult(preparation.Status);
            }

            // RFC 7530 16.10.5 leaves the open modes a lock needs to the exported file system; the files here follow POSIX
            // fcntl, where a write lock needs an open for writing and a read lock an open for reading (NFS4ERR_OPENMODE).
            // RFC 7530 9.1.7: NFS4ERR_OPENMODE advances the seqid like any refused LOCK.
            uint openAccess = preparation.PendingOperation.OpenState.ShareAccess;
            if ((exclusive && (openAccess & (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_WRITE) == 0U)
                || (!exclusive && (openAccess & (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_READ) == 0U))
            {
                _stateManager.CommitLockRefused(preparation.PendingOperation);
                return CreateLockResult(nfsstat4.NFS4ERR_OPENMODE);
            }

            preparation.PendingOperation.Target = refreshedHandle.Target;
            preparation.PendingOperation.Offset = arguments.offset.Value;
            preparation.PendingOperation.Length = arguments.length.Value;
            preparation.PendingOperation.Exclusive = exclusive;

            NfsLockRequest request = CreateHostLockRequest(
                NfsLockOperation.Lock,
                refreshedHandle.Target,
                preparation.PendingOperation.ClientId,
                preparation.PendingOperation.OwnerBytes,
                arguments.offset.Value,
                arguments.length.Value,
                exclusive,
                block,
                arguments.reclaim,
                cancellationToken);
            await _stateManager.WaitForRevocationAsync(cancellationToken).ConfigureAwait(false);
            NfsLockResponse response =
                await _server.Capabilities.ProtocolLocking!.ProcessLockAsync(request).ConfigureAwait(false);
            if (response.Disposition == NfsLockDisposition.Granted)
            {
                Nfs40LockTransitionResult transition =
                    _stateManager.CommitLockGranted(preparation.PendingOperation);
                return CreateLockResult(
                    transition.Status,
                    transition.Status == nfsstat4.NFS4_OK
                        ? new LOCK4resok
                        {
                            lock_stateid = transition.StateId,
                        }
                        : null);
            }

            _stateManager.CommitLockRefused(preparation.PendingOperation);
            return CreateLockResult(
                MapLockDisposition(response.Disposition),
                deniedPayload: CreateDeniedLock(response.Conflict, arguments.offset.Value, arguments.length.Value, protocolLockType));
        }

        private async Task<Nfs40CompoundOperationResult> HandleLockTestAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            LOCKT4args? arguments = operation.oplockt;
            if (arguments is null)
            {
                return CreateLockTestResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLockTestResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (_server.Capabilities.ProtocolLocking is null)
            {
                return CreateLockTestResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateLockTestResult(refreshStatus);
            }

            nfsstat4 handleStatus = ValidateLockableFile(refreshedHandle.PathInfo);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockTestResult(handleStatus);
            }

            if (!TryMapLockType(arguments.locktype, out nfs_lock_type4 protocolLockType, out bool exclusive, out _, out nfsstat4 typeStatus))
            {
                return CreateLockTestResult(typeStatus);
            }

            if (arguments.offset is null || arguments.length is null || arguments.owner?.clientid is null || arguments.owner.owner is null)
            {
                return CreateLockTestResult(nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 validationStatus = await _stateManager.ValidateLockTestAsync(arguments.owner.clientid, arguments.owner.owner, cancellationToken).ConfigureAwait(false);
            if (validationStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockTestResult(validationStatus);
            }

            NfsLockRequest request = CreateHostLockRequest(
                NfsLockOperation.Test,
                refreshedHandle.Target,
                arguments.owner.clientid.Value,
                arguments.owner.owner,
                arguments.offset.Value,
                arguments.length.Value,
                exclusive,
                block: false,
                reclaim: false,
                cancellationToken);
            NfsLockResponse response =
                await _server.Capabilities.ProtocolLocking!.ProcessLockAsync(request).ConfigureAwait(false);
            return CreateLockTestResult(
                MapLockDisposition(response.Disposition),
                deniedPayload: CreateDeniedLock(response.Conflict, arguments.offset.Value, arguments.length.Value, protocolLockType));
        }

        private async Task<Nfs40CompoundOperationResult> HandleLockUnlockAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            LOCKU4args? arguments = operation.oplocku;
            if (arguments is null)
            {
                return CreateLockUnlockResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLockUnlockResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (_server.Capabilities.ProtocolLocking is null)
            {
                return CreateLockUnlockResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateLockUnlockResult(refreshStatus);
            }

            nfsstat4 handleStatus = ValidateLockableFile(refreshedHandle.PathInfo);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateLockUnlockResult(handleStatus);
            }

            if (!TryMapLockType(arguments.locktype, out _, out bool exclusive, out _, out nfsstat4 typeStatus))
            {
                return CreateLockUnlockResult(typeStatus);
            }

            if (arguments.offset is null || arguments.length is null)
            {
                return CreateLockUnlockResult(nfsstat4.NFS4ERR_BADXDR);
            }

            string fileKey = BuildOpenFileKey(refreshedHandle);
            Nfs40LockPreparationResult preparation =
                _stateManager.PrepareUnlock(arguments.lock_stateid, arguments.seqid, fileKey);
            if (preparation.Status != nfsstat4.NFS4_OK || preparation.PendingOperation is null)
            {
                return CreateLockUnlockResult(preparation.Status);
            }

            // The state layer tracks the ranges each lock stateid holds, so it needs the range a LOCKU releases.
            preparation.PendingOperation.Offset = arguments.offset.Value;
            preparation.PendingOperation.Length = arguments.length.Value;
            NfsLockRequest request = CreateHostLockRequest(
                NfsLockOperation.Unlock,
                refreshedHandle.Target,
                preparation.PendingOperation.ClientId,
                preparation.PendingOperation.OwnerBytes,
                arguments.offset.Value,
                arguments.length.Value,
                exclusive,
                block: false,
                reclaim: false,
                cancellationToken);
            NfsLockResponse response =
                await _server.Capabilities.ProtocolLocking!.ProcessLockAsync(request).ConfigureAwait(false);
            if (response.Disposition != NfsLockDisposition.Granted)
            {
                _stateManager.CommitLockRefused(preparation.PendingOperation);
                return CreateLockUnlockResult(MapLockDisposition(response.Disposition));
            }

            Nfs40LockTransitionResult transition =
                _stateManager.CommitUnlock(preparation.PendingOperation);
            return CreateLockUnlockResult(transition.Status, transition.StateId);
        }

        private async Task<Nfs40CompoundOperationResult> HandleLookupAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            LOOKUP4args? arguments = operation.oplookup;
            if (arguments is null)
            {
                return CreateLookupResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLookupResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateLookupResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateLookupResult(
                    refreshedHandle.PathInfo.Kind == NfsPathKind.SymbolicLink
                        ? nfsstat4.NFS4ERR_SYMLINK
                        : IsUnsupportedObject(refreshedHandle.PathInfo)
                            ? nfsstat4.NFS4ERR_NOTSUPP
                            : nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.objname, out string entryName, out nfsstat4 nameStatus))
            {
                return CreateLookupResult(nameStatus);
            }

            NfsLookupPathResponse lookupResponse;
            try
            {
                lookupResponse =
                    await _server.Settings.InstrumentedFileSystem.LookupPathAsync(
                        new NfsLookupPathRequest(
                            refreshedHandle.Target.SourcePath,
                            entryName,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // RFC 7530 16.13.4: a directory that may not be searched (mode 000) is NFS4ERR_ACCESS.
                return CreateLookupResult(nfsstat4.NFS4ERR_ACCESS);
            }

            NfsPathInfo childPathInfo = lookupResponse.PathInfo;
            if (!childPathInfo.Exists)
            {
                return CreateLookupResult(nfsstat4.NFS4ERR_NOENT);
            }

            if (IsUnsupportedObject(childPathInfo))
            {
                return CreateLookupResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            NfsFileHandleTarget childTarget = new NfsFileHandleTarget(
                refreshedHandle.Target.ExportPath,
                childPathInfo.Path,
                childPathInfo.Identity);
            NfsFileHandle childFileHandle =
                await _server.CreateFileHandleAsync(childTarget, cancellationToken).ConfigureAwait(false);
            state.SetCurrentHandle(new Nfs40CompoundResolvedHandle(childFileHandle, childTarget, childPathInfo));
            return CreateLookupResult(nfsstat4.NFS4_OK);
        }

        private async Task<Nfs40CompoundOperationResult> HandleLookupParentAsync(
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateLookupParentResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateLookupParentResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedHandle.PathInfo))
            {
                return CreateLookupParentResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateLookupParentResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            (Nfs40CompoundResolvedHandle? parentHandle, nfsstat4 parentStatus) =
                await TryResolveParentHandleAsync(refreshedHandle, cancellationToken).ConfigureAwait(false);
            if (parentHandle is null)
            {
                return CreateLookupParentResult(parentStatus);
            }

            state.SetCurrentHandle(parentHandle);
            return CreateLookupParentResult(nfsstat4.NFS4_OK);
        }

        private Nfs40CompoundOperationResult HandleClose(nfs_argop4 operation, Nfs40CompoundState state)
        {
            CLOSE4args? arguments = operation.opclose;
            if (arguments is null)
            {
                return CreateCloseResult(nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 handleStatus = GetOpenStateFileKey(state, out string fileKey);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateCloseResult(handleStatus);
            }

            Nfs40OpenStateTransitionResult transition =
                _stateManager.CloseOpen(arguments.open_stateid, arguments.seqid, fileKey);
            return CreateCloseResult(transition.Status, transition.StateId);
        }

        private async Task<Nfs40CompoundOperationResult> HandleCommitAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            COMMIT4args? arguments = operation.opcommit;
            if (arguments?.offset is null || arguments.count is null)
            {
                return CreateCommitResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateCommitResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateCommitResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateCommitResult(nfsstat4.NFS4ERR_ISDIR);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateCommitResult(
                    IsUnsupportedObject(refreshedHandle.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            NfsCommitFileResponse commitResponse;
            try
            {
                commitResponse =
                    await _server.Settings.InstrumentedFileSystem.CommitFileAsync(
                        new NfsCommitFileRequest(
                            refreshedHandle.Target.SourcePath,
                            arguments.offset.Value,
                            arguments.count.Value,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException
                || exception is IOException
                || exception is NotSupportedException
                || exception is DirectoryNotFoundException
                || exception is FileNotFoundException
                || exception is PathTooLongException
                || exception is ArgumentException
                || exception is OverflowException)
            {
                return CreateCommitResult(Nfs40MutationSupport.MapCommitException(exception));
            }

            if (!commitResponse.PathInfo.Exists)
            {
                return CreateCommitResult(nfsstat4.NFS4ERR_STALE);
            }

            if (commitResponse.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateCommitResult(nfsstat4.NFS4ERR_ISDIR);
            }

            if (commitResponse.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateCommitResult(
                    IsUnsupportedObject(commitResponse.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            return CreateCommitResult(
                nfsstat4.NFS4_OK,
                new COMMIT4resok
                {
                    writeverf = CreateWriteVerifier(_writeState.GetWriteVerifierBytes()),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleOpenAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            OpenNFS.Server.Internal.State.NfsRemovedFileCoordinator? removedFiles = _server.Settings.RemovedFiles;
            if (removedFiles is null || !removedFiles.RetainsRemovedFiles)
            {
                return await HandleOpenUnderNameLockAsync(operation, state, cancellationToken).ConfigureAwait(false);
            }

            // RFC 7530 16.25: a REMOVE of an open file keeps it until the last CLOSE. The OPEN holds the name it opens from
            // the lookup until its state is recorded, so a REMOVE on another connection either sees the open and keeps the
            // file, or removes the name first and this OPEN gets NFS4ERR_NOENT; it never yields an open of a file that was
            // removed without being kept.
            for (int attempt = 0; attempt < MaximumOpenNameLockAttempts; attempt++)
            {
                string? name = await GetOpenNameAsync(operation.opopen, state, cancellationToken).ConfigureAwait(false);
                using OpenNFS.Server.Internal.State.NfsSourcePathLock names =
                    await removedFiles.LockNamesAsync(new string?[] { name }, cancellationToken).ConfigureAwait(false);
                names.EnterFlow();
                string? lockedName = await GetOpenNameAsync(operation.opopen, state, cancellationToken).ConfigureAwait(false);
                if (name is null || string.Equals(name, lockedName, StringComparison.Ordinal) || attempt == MaximumOpenNameLockAttempts - 1)
                {
                    return await HandleOpenUnderNameLockAsync(operation, state, cancellationToken).ConfigureAwait(false);
                }
            }

            return await HandleOpenUnderNameLockAsync(operation, state, cancellationToken).ConfigureAwait(false);
        }

        private async Task<string?> GetOpenNameAsync(OPEN4args? arguments, Nfs40CompoundState state, CancellationToken cancellationToken)
        {
            if (arguments?.claim?.claim is null || !state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return null;
            }

            Nfs40CompoundResolvedHandle? refreshedHandle = (await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false)).Item1;
            if (refreshedHandle is null)
            {
                return null;
            }

            string sourcePath = refreshedHandle.Target.SourcePath;
            if (arguments.claim.claim.Value != open_claim_type4.CLAIM_NULL)
            {
                return sourcePath;
            }

            return Nfs40MutationSupport.TryReadComponent(arguments.claim.file, out string entryName, out _)
                ? OpenNFS.Server.Internal.NfsSourcePath.Combine(sourcePath, entryName)
                : null;
        }

        private async Task<Nfs40CompoundOperationResult> HandleOpenUnderNameLockAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            OPEN4args? arguments = operation.opopen;
            if (arguments is null)
            {
                return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateOpenResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateOpenResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedHandle.PathInfo))
            {
                return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            open_claim_type4? claimType = arguments.claim?.claim;
            if (!claimType.HasValue)
            {
                return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
            }

            string entryName;
            switch (claimType.Value)
            {
                case open_claim_type4.CLAIM_NULL:
                    if (!Nfs40MutationSupport.TryReadComponent(arguments.claim?.file, out entryName, out nfsstat4 claimStatus))
                    {
                        return CreateOpenResult(claimStatus);
                    }

                    break;

                case open_claim_type4.CLAIM_PREVIOUS:
                    entryName = string.Empty;
                    break;

                case open_claim_type4.CLAIM_DELEGATE_CUR:
                    // RFC 7530 10.4.4 and 16.16.5: an open the client did locally under its delegation, named by the
                    // delegation stateid and the file's name in the current directory.
                    if (arguments.claim?.delegate_cur_info?.delegate_stateid is null)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
                    }

                    if (!Nfs40MutationSupport.TryReadComponent(arguments.claim.delegate_cur_info.file, out entryName, out nfsstat4 delegateClaimStatus))
                    {
                        return CreateOpenResult(delegateClaimStatus);
                    }

                    break;

                case open_claim_type4.CLAIM_DELEGATE_PREV:
                    // RFC 7530 16.16.5: CLAIM_DELEGATE_PREV is optional; a server that does not support it returns
                    // NFS4ERR_NOTSUPP (and NFS4ERR_NOTSUPP for DELEGPURGE).
                    return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);

                default:
                    return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
            }

            opentype4? openType = arguments.openhow?.opentype;
            if (!openType.HasValue)
            {
                return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs40OpenStateTransitionResult transition;
            NfsPathInfo beforeChangePathInfo = refreshedHandle.PathInfo;
            NfsPathInfo afterChangePathInfo = beforeChangePathInfo;
            Nfs40CompoundResolvedHandle? openedHandle = null;
            string fileKey;
            int[] appliedCreateAttributeIds = Array.Empty<int>();

            bool delegateCurrent = claimType.Value == open_claim_type4.CLAIM_DELEGATE_CUR;
            switch (claimType.Value)
            {
                case open_claim_type4.CLAIM_NULL:
                case open_claim_type4.CLAIM_DELEGATE_CUR:
                {
                    if (refreshedHandle.PathInfo.Kind != NfsPathKind.Directory)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_NOTDIR);
                    }

                    string targetSourcePath;
                    NfsFileHandleTarget? existingTarget = null;
                    if (_server.Settings.UsesOpaqueIdentity)
                    {
                        // Opaque identifiers are never combined: the child's identity comes from the host's LOOKUP answer.
                        // A name that does not exist yet has no open state, so validation uses a key nothing else holds.
                        NfsPathInfo existingChildPathInfo =
                            await LookupChildPathInfoAsync(refreshedHandle.Target, entryName, cancellationToken).ConfigureAwait(false);
                        if (existingChildPathInfo.Exists)
                        {
                            NfsFileHandleTarget existingChildTarget = new NfsFileHandleTarget(
                                refreshedHandle.Target.ExportPath,
                                existingChildPathInfo.Path,
                                existingChildPathInfo.Identity);
                            fileKey = Nfs40CompoundFileKeySupport.BuildOpenFileKey(true, existingChildTarget, existingChildPathInfo);
                            targetSourcePath = existingChildPathInfo.Path;
                            existingTarget = existingChildTarget;
                        }
                        else
                        {
                            fileKey = "pending|" + Guid.NewGuid().ToString("N");
                            targetSourcePath = refreshedHandle.Target.SourcePath;
                        }
                    }
                    else
                    {
                        targetSourcePath = OpenNFS.Server.Internal.NfsSourcePath.Combine(refreshedHandle.Target.SourcePath, entryName);
                        fileKey = Nfs40CompoundFileKeySupport.BuildOpenFileKey(refreshedHandle.Target.ExportPath, targetSourcePath);
                        existingTarget = new NfsFileHandleTarget(refreshedHandle.Target.ExportPath, targetSourcePath);
                    }


                    if (delegateCurrent)
                    {
                        nfsstat4 claimStatus = _stateManager.ValidateDelegateCurrentClaim(
                            arguments.claim!.delegate_cur_info!.delegate_stateid,
                            arguments.owner?.clientid?.Value ?? 0UL,
                            fileKey);
                        if (claimStatus != nfsstat4.NFS4_OK)
                        {
                            return CreateOpenResult(claimStatus);
                        }
                    }

                    nfsstat4 validationStatus = await _stateManager.ValidateOpenAsync(
                        arguments.owner?.clientid,
                        arguments.owner?.owner ?? Array.Empty<byte>(),
                        arguments.seqid,
                        fileKey,
                        arguments.share_access,
                        arguments.share_deny,
                        delegateCurrent,
                        cancellationToken).ConfigureAwait(false);
                    // RFC 7530 10.4.4: a client of another listener of this server holding a conflicting delegation is
                    // another client; the OPEN waits while it is recalled.
                    if (validationStatus == nfsstat4.NFS4_OK
                        && !delegateCurrent
                        && existingTarget is not null
                        && await RecallOtherListenersAsync(existingTarget, !Nfs40StateManager.Writes(arguments.share_access) && !Nfs40StateManager.DeniesRead(arguments.share_deny), NfsDelegationRecallReason.OpenConflict, cancellationToken).ConfigureAwait(false))
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_DELAY);
                    }

                    if (validationStatus != nfsstat4.NFS4_OK)
                    {
                        if (validationStatus == nfsstat4.NFS4ERR_DELAY)
                        {
                            // RFC 7530 10.4 and 16.16.5: the conflicting delegations are recalled while the OPEN waits.
                            await _delegations.StartRecallsAsync(
                                _stateManager.CollectOpenConflicts(
                                    fileKey,
                                    arguments.owner?.clientid?.Value ?? 0UL,
                                    arguments.share_access,
                                    arguments.share_deny),
                                NfsDelegationRecallReason.OpenConflict,
                                cancellationToken).ConfigureAwait(false);
                        }

                        // RFC 7530 16.16.5: a GUARDED4 create of a name that exists is NFS4ERR_EXIST, whatever the share
                        // reservations of the existing file would say about an OPEN of it.
                        if (validationStatus == nfsstat4.NFS4ERR_SHARE_DENIED
                            && openType == opentype4.OPEN4_CREATE
                            && arguments.openhow?.how?.mode == createmode4.GUARDED4
                            && (await LookupChildPathInfoAsync(refreshedHandle.Target, entryName, cancellationToken).ConfigureAwait(false)).Exists)
                        {
                            return CreateOpenResult(nfsstat4.NFS4ERR_EXIST);
                        }

                        return CreateOpenResult(validationStatus);
                    }

                    switch (openType.Value)
                    {
                        case opentype4.OPEN4_NOCREATE:
                        {
                            NfsPathInfo childPathInfo =
                                await LookupChildPathInfoAsync(refreshedHandle.Target, entryName, cancellationToken).ConfigureAwait(false);
                            if (!childPathInfo.Exists)
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_NOENT);
                            }

                            if (IsUnsupportedObject(childPathInfo))
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);
                            }

                            if (childPathInfo.Kind == NfsPathKind.Directory)
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_ISDIR);
                            }

                            // RFC 7530 16.16.5: a symbolic link or a special file is NFS4ERR_SYMLINK.
                            if (childPathInfo.Kind == NfsPathKind.SymbolicLink || childPathInfo.Kind == NfsPathKind.Other)
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_SYMLINK);
                            }

                            if (!await OpenNFS.Server.Internal.NfsHostExtensionCalls.MayOpenAsync(_server.Settings, childPathInfo.Path, childPathInfo.Kind, arguments.share_access, false, cancellationToken).ConfigureAwait(false))
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_ACCESS);
                            }

                            openedHandle = await CreateResolvedHandleAsync(
                                new NfsFileHandleTarget(refreshedHandle.Target.ExportPath, childPathInfo.Path, childPathInfo.Identity),
                                cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        case opentype4.OPEN4_CREATE:
                        {
                            createhow4? createHow = arguments.openhow?.how;
                            createmode4? createMode = createHow?.mode;
                            if (!createMode.HasValue)
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
                            }

                            // RFC 7530 16.16.5: EXCLUSIVE4 carries a verifier instead of attributes; the server keeps it
                            // in time_access and time_modify of the new file, so a retransmission finds the same verifier.
                            bool exclusive = createMode.Value == createmode4.EXCLUSIVE4;
                            byte[]? exclusiveVerifier = null;
                            if (exclusive)
                            {
                                exclusiveVerifier = createHow!.createverf?.Value;
                                if (exclusiveVerifier is null || exclusiveVerifier.Length != 8)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
                                }
                            }
                            else if (createHow?.createattrs is null)
                            {
                                return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
                            }

                            Nfs40SetAttributeUpdate? createAttributes = null;
                            if (exclusive)
                            {
                                Nfs40ExclusiveCreateVerifier.ToTimes(exclusiveVerifier!, out DateTimeOffset verifierAccessTime, out DateTimeOffset verifierModifyTime);
                                createAttributes = new Nfs40SetAttributeUpdate(null, null, null, accessTimeUtc: verifierAccessTime, modificationTimeUtc: verifierModifyTime);
                            }
                            else if (HasRequestedAttributes(createHow!.createattrs!)
                                && !Nfs40AttributeEncoder.TryReadSettableAttributes(
                                    createHow.createattrs,
                                    includeIdentityAttributes: _server.Capabilities.IdMapper is not null,
                                    includeAclAttributes: _server.Capabilities.Acls is not null,
                                    includeMutationAttributes: _server.Capabilities.AttributeMutation is not null,
                                    out createAttributes,
                                    out nfsstat4 createAttributesStatus))
                            {
                                // RFC 7530 16.16.4: a read-only attribute in createattrs is NFS4ERR_INVAL, an
                                // unsupported one NFS4ERR_ATTRNOTSUPP.
                                return CreateOpenResult(createAttributesStatus);
                            }

                            NfsPathInfo childPathInfo =
                                await LookupChildPathInfoAsync(refreshedHandle.Target, entryName, cancellationToken).ConfigureAwait(false);
                            if (childPathInfo.Exists)
                            {
                                if (IsUnsupportedObject(childPathInfo))
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);
                                }

                                if (createMode.Value == createmode4.GUARDED4)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_EXIST);
                                }

                                if (exclusive)
                                {
                                    // RFC 7530 16.16.5: an existing file with the same verifier is a retransmitted
                                    // exclusive create and is opened; anything else is NFS4ERR_EXIST.
                                    if (childPathInfo.Kind != NfsPathKind.File || !Nfs40ExclusiveCreateVerifier.Matches(childPathInfo, exclusiveVerifier!))
                                    {
                                        return CreateOpenResult(nfsstat4.NFS4ERR_EXIST);
                                    }

                                    openedHandle = await CreateResolvedHandleAsync(
                                        new NfsFileHandleTarget(refreshedHandle.Target.ExportPath, childPathInfo.Path, childPathInfo.Identity),
                                        cancellationToken).ConfigureAwait(false);
                                    appliedCreateAttributeIds = Nfs40ExclusiveCreateVerifier.AttributeIds;
                                    break;
                                }

                                if (childPathInfo.Kind == NfsPathKind.Directory)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_ISDIR);
                                }

                                // RFC 7530 16.16.5: a symbolic link or a special file is NFS4ERR_SYMLINK.
                                if (childPathInfo.Kind == NfsPathKind.SymbolicLink || childPathInfo.Kind == NfsPathKind.Other)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_SYMLINK);
                                }

                                if (!await OpenNFS.Server.Internal.NfsHostExtensionCalls.MayOpenAsync(_server.Settings, childPathInfo.Path, childPathInfo.Kind, arguments.share_access, false, cancellationToken).ConfigureAwait(false))
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_ACCESS);
                                }

                                openedHandle = await CreateResolvedHandleAsync(
                                    new NfsFileHandleTarget(refreshedHandle.Target.ExportPath, childPathInfo.Path, childPathInfo.Identity),
                                    cancellationToken).ConfigureAwait(false);

                                if (createAttributes is not null)
                                {
                                    (nfsstat4 existingAttributeStatus, int[] existingAttributeIds) =
                                        await ApplyCreateAttributesAsync(openedHandle, createAttributes, existingFile: true, cancellationToken).ConfigureAwait(false);
                                    if (existingAttributeStatus != nfsstat4.NFS4_OK)
                                    {
                                        return CreateOpenResult(existingAttributeStatus);
                                    }

                                    appliedCreateAttributeIds = existingAttributeIds;
                                }

                                break;
                            }

                            try
                            {
                                NfsCreatePathResponse createResponse =
                                    await _server.Settings.InstrumentedFileSystem.CreatePathAsync(
                                        new NfsCreatePathRequest(
                                            refreshedHandle.Target.SourcePath,
                                            entryName,
                                            NfsPathKind.File,
                                            failIfExists: true,
                                            cancellationToken)).ConfigureAwait(false);

                                if (!createResponse.CreatedNew)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_EXIST);
                                }

                                if (!createResponse.PathInfo.Exists)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_SERVERFAULT);
                                }

                                if (IsUnsupportedObject(createResponse.PathInfo))
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);
                                }

                                if (createResponse.PathInfo.Kind != NfsPathKind.File)
                                {
                                    return CreateOpenResult(nfsstat4.NFS4ERR_SERVERFAULT);
                                }

                                openedHandle = await CreateResolvedHandleAsync(
                                    new NfsFileHandleTarget(
                                        refreshedHandle.Target.ExportPath,
                                        createResponse.PathInfo.Path,
                                        createResponse.PathInfo.Identity),
                                    cancellationToken).ConfigureAwait(false);

                                if (createAttributes is not null)
                                {
                                    (nfsstat4 createdAttributeStatus, int[] createdAttributeIds) =
                                        await ApplyCreateAttributesAsync(openedHandle, createAttributes, existingFile: false, cancellationToken).ConfigureAwait(false);
                                    if (createdAttributeStatus != nfsstat4.NFS4_OK)
                                    {
                                        return CreateOpenResult(createdAttributeStatus);
                                    }

                                    appliedCreateAttributeIds = createdAttributeIds;
                                }

                                afterChangePathInfo =
                                    await GetPathInfoAsync(refreshedHandle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
                            }
                            catch (Exception exception) when (
                                exception is UnauthorizedAccessException
                                || exception is IOException
                                || exception is NotSupportedException
                                || exception is DirectoryNotFoundException
                                || exception is FileNotFoundException
                                || exception is PathTooLongException
                                || exception is ArgumentException)
                            {
                                return CreateOpenResult(Nfs40MutationSupport.MapCreateException(exception));
                            }

                            break;
                        }

                        default:
                            return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
                    }

                    if (openedHandle is null)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_SERVERFAULT);
                    }

                    if (_server.Settings.UsesOpaqueIdentity)
                    {
                        fileKey = BuildOpenFileKey(openedHandle);
                    }

                    transition = await _stateManager.OpenAsync(
                        arguments.owner?.clientid,
                        arguments.owner?.owner ?? Array.Empty<byte>(),
                        arguments.seqid,
                        fileKey,
                        arguments.share_access,
                        arguments.share_deny,
                        delegateCurrent,
                        cancellationToken).ConfigureAwait(false);
                    if (transition.Status != nfsstat4.NFS4_OK)
                    {
                        if (transition.Status == nfsstat4.NFS4ERR_DELAY)
                        {
                            await _delegations.StartRecallsAsync(
                                transition.RecallRequests.Count > 0
                                    ? transition.RecallRequests
                                    : _stateManager.CollectOpenConflicts(
                                        fileKey,
                                        arguments.owner?.clientid?.Value ?? 0UL,
                                        arguments.share_access,
                                        arguments.share_deny),
                                NfsDelegationRecallReason.OpenConflict,
                                cancellationToken).ConfigureAwait(false);
                        }

                        return CreateOpenResult(transition.Status);
                    }

                    break;
                }

                case open_claim_type4.CLAIM_PREVIOUS:
                {
                    // RFC 7530 10.2.1 and 16.16.5: a reclaim may claim a delegation (delegate_type READ or WRITE), which is
                    // then always granted, recalled at once while the callback path is unproven.
                    if (arguments.claim?.delegate_type is not (open_delegation_type4.OPEN_DELEGATE_NONE
                        or open_delegation_type4.OPEN_DELEGATE_READ
                        or open_delegation_type4.OPEN_DELEGATE_WRITE))
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_INVAL);
                    }

                    if (openType.Value != opentype4.OPEN4_NOCREATE)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_INVAL);
                    }

                    if (refreshedHandle.PathInfo.Kind == NfsPathKind.Directory)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_ISDIR);
                    }

                    if (refreshedHandle.PathInfo.Kind == NfsPathKind.SymbolicLink)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_SYMLINK);
                    }

                    if (refreshedHandle.PathInfo.Kind != NfsPathKind.File)
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);
                    }

                    if (!await OpenNFS.Server.Internal.NfsHostExtensionCalls.MayOpenAsync(_server.Settings, refreshedHandle.Target.SourcePath, refreshedHandle.PathInfo.Kind, arguments.share_access, true, cancellationToken).ConfigureAwait(false))
                    {
                        return CreateOpenResult(nfsstat4.NFS4ERR_ACCESS);
                    }

                    fileKey = BuildOpenFileKey(refreshedHandle);
                    openedHandle = refreshedHandle;
                    transition = await _stateManager.ReclaimOpenAsync(
                        arguments.owner?.clientid,
                        arguments.owner?.owner ?? Array.Empty<byte>(),
                        arguments.seqid,
                        fileKey,
                        arguments.share_access,
                        arguments.share_deny,
                        cancellationToken).ConfigureAwait(false);
                    if (transition.Status != nfsstat4.NFS4_OK)
                    {
                        return CreateOpenResult(transition.Status);
                    }

                    break;
                }

                case open_claim_type4.CLAIM_DELEGATE_PREV:
                    return CreateOpenResult(nfsstat4.NFS4ERR_NOTSUPP);

                default:
                    return CreateOpenResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (openedHandle is not null)
            {
                await RetainOpenedObjectAsync(fileKey, openedHandle, cancellationToken).ConfigureAwait(false);
            }

            state.LastClientId = arguments.owner?.clientid?.Value ?? 0UL;
            open_delegation4 delegation = CreateNoDelegation();
            if (openedHandle is not null && !delegateCurrent)
            {
                delegation = await TryGrantOpenDelegationAsync(
                    arguments,
                    transition.StateId,
                    openedHandle,
                    claimType.Value == open_claim_type4.CLAIM_PREVIOUS
                        ? arguments.claim!.delegate_type!.Value
                        : open_delegation_type4.OPEN_DELEGATE_NONE,
                    cancellationToken).ConfigureAwait(false);
            }

            state.SetCurrentHandle(openedHandle!);
            return CreateOpenResult(
                nfsstat4.NFS4_OK,
                new OPEN4resok
                {
                    stateid = transition.StateId,
                    cinfo = Nfs40MutationSupport.CreateChangeInfo(beforeChangePathInfo, afterChangePathInfo),
                    rflags = (transition.RequiresConfirmation
                        ? (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM
                        : 0U)
                        | (_server.Capabilities.ProtocolLocking is null ? 0U : (uint)Nfs40Constants.OPEN4_RESULT_LOCKTYPE_POSIX),
                    attrset = appliedCreateAttributeIds.Length == 0
                        ? Nfs40MutationSupport.CreateEmptyAttributeSet()
                        : Nfs40AttributeEncoder.CreateBitmap(appliedCreateAttributeIds),
                    delegation = delegation,
                });
        }

        private Nfs40CompoundOperationResult HandleOpenConfirm(nfs_argop4 operation, Nfs40CompoundState state)
        {
            OPEN_CONFIRM4args? arguments = operation.opopen_confirm;
            if (arguments is null)
            {
                return CreateOpenConfirmResult(nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 handleStatus = GetOpenStateFileKey(state, out string fileKey);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateOpenConfirmResult(handleStatus);
            }

            Nfs40OpenStateTransitionResult transition =
                _stateManager.ConfirmOpen(arguments.open_stateid, arguments.seqid, fileKey);
            return CreateOpenConfirmResult(
                transition.Status,
                transition.Status == nfsstat4.NFS4_OK
                    ? new OPEN_CONFIRM4resok
                    {
                        open_stateid = transition.StateId,
                    }
                    : null);
        }

        private Nfs40CompoundOperationResult HandleOpenDowngrade(nfs_argop4 operation, Nfs40CompoundState state)
        {
            OPEN_DOWNGRADE4args? arguments = operation.opopen_downgrade;
            if (arguments is null)
            {
                return CreateOpenDowngradeResult(nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 handleStatus = GetOpenStateFileKey(state, out string fileKey);
            if (handleStatus != nfsstat4.NFS4_OK)
            {
                return CreateOpenDowngradeResult(handleStatus);
            }

            Nfs40OpenStateTransitionResult transition =
                _stateManager.DowngradeOpen(
                    arguments.open_stateid,
                    arguments.seqid,
                    arguments.share_access,
                    arguments.share_deny,
                    fileKey);
            return CreateOpenDowngradeResult(
                transition.Status,
                transition.Status == nfsstat4.NFS4_OK
                    ? new OPEN_DOWNGRADE4resok
                    {
                        open_stateid = transition.StateId,
                    }
                    : null);
        }

        /// <summary>
        /// RFC 7530 16.2.4, 16.18.4 and 16.19.4: CLOSE, OPEN_CONFIRM and OPEN_DOWNGRADE act on the open of the current
        /// filehandle, so without one they are NFS4ERR_NOFILEHANDLE and on a directory NFS4ERR_ISDIR; the open stateid must
        /// then belong to that file (9.1.4.4, NFS4ERR_BAD_STATEID otherwise).
        /// </summary>
        private nfsstat4 GetOpenStateFileKey(Nfs40CompoundState state, out string fileKey)
        {
            fileKey = string.Empty;
            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle) || currentHandle is null)
            {
                return nfsstat4.NFS4ERR_NOFILEHANDLE;
            }

            if (currentHandle.PathInfo.Kind == NfsPathKind.Directory)
            {
                return nfsstat4.NFS4ERR_ISDIR;
            }

            fileKey = BuildOpenFileKey(currentHandle);
            return nfsstat4.NFS4_OK;
        }

        private Nfs40CompoundOperationResult HandleRenew(nfs_argop4 operation)
        {
            RENEW4args? arguments = operation.oprenew;
            if (arguments is null)
            {
                return CreateRenewResult(nfsstat4.NFS4ERR_BADXDR);
            }

            return CreateRenewResult(_stateManager.RenewClient(arguments.clientid));
        }

        private async Task<Nfs40CompoundOperationResult> HandleDelegationReturnAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            DELEGRETURN4args? arguments = operation.opdelegreturn;
            if (arguments?.deleg_stateid is null)
            {
                return CreateDelegationReturnResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateDelegationReturnResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateDelegationReturnResult(refreshStatus);
            }

            string fileKey = BuildOpenFileKey(refreshedHandle);
            Nfs40DelegationTransitionResult transition =
                _stateManager.ReturnDelegation(arguments.deleg_stateid, fileKey);
            if (transition.Status != nfsstat4.NFS4_OK)
            {
                return CreateDelegationReturnResult(transition.Status);
            }

            if (_server.Capabilities.Delegations is not null && transition.DelegationState is not null)
            {
                await _server.Capabilities.TrackedDelegations!.ReturnDelegationAsync(
                    new NfsReturnDelegationRequest(
                        refreshedHandle.Target.ExportPath,
                        refreshedHandle.Target.SourcePath,
                        transition.DelegationState.ClientId,
                        transition.DelegationState.DelegationKind,
                        transition.DelegationState.StateId.other ?? Array.Empty<byte>(),
                        cancellationToken)).ConfigureAwait(false);
            }

            return CreateDelegationReturnResult(nfsstat4.NFS4_OK);
        }

        private Nfs40CompoundOperationResult HandleSetClientId(nfs_argop4 operation)
        {
            SETCLIENTID4args? arguments = operation.opsetclientid;
            if (arguments is null)
            {
                return CreateSetClientIdResult(nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs40ClientRegistrationResult registration =
                _stateManager.RegisterClient(arguments.client, arguments.callback, arguments.callback_ident, GetCallerPrincipal());
            return CreateSetClientIdResult(
                registration.Status,
                registration.Status == nfsstat4.NFS4_OK
                    ? new SETCLIENTID4resok
                    {
                        clientid = new clientid4
                        {
                            Value = registration.ClientId,
                        },
                        setclientid_confirm = new verifier4
                        {
                            Value = registration.ConfirmationVerifier,
                        },
                    }
                    : null,
                new clientaddr4
                {
                    // RFC 7530 16.33.3: NFS4ERR_CLID_INUSE returns the callback address of the client using the id.
                    r_netid = registration.ClientUsingNetId,
                    r_addr = registration.ClientUsingAddress,
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleSetClientIdConfirmAsync(nfs_argop4 operation, CancellationToken cancellationToken)
        {
            SETCLIENTID_CONFIRM4args? arguments = operation.opsetclientid_confirm;
            if (arguments is null)
            {
                return CreateSetClientIdConfirmResult(nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 status = _stateManager.ConfirmClient(arguments.clientid, arguments.setclientid_confirm, GetCallerPrincipal());
            if (status == nfsstat4.NFS4_OK)
            {
                // RFC 7530 10.2 and 16.33.5: the callback path is probed with CB_NULL once confirmed, before any delegation.
                // The reply waits briefly for the probe so the client's first OPEN can already get a delegation; a slow
                // or absent callback service finishes in the background.
                await _delegations.ProbeConfirmedClientAsync(arguments.clientid?.Value ?? 0UL, cancellationToken).ConfigureAwait(false);
            }

            return CreateSetClientIdConfirmResult(status);
        }

        /// <summary>
        /// The principal SETCLIENTID and SETCLIENTID_CONFIRM compare (RFC 7530 16.33.5 and 16.34.5): the RPCSEC_GSS
        /// principal, the AUTH_SYS uid, or the flavor alone.
        /// </summary>
        private static string GetCallerPrincipal()
        {
            NfsCallerContext? caller = NfsCallerContextScope.Current;
            if (caller is null)
            {
                return string.Empty;
            }

            if (caller.GssPrincipal is not null)
            {
                return "gss:" + caller.GssPrincipal;
            }

            if (caller.AuthSys is not null)
            {
                return "sys:" + caller.AuthSys.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return "flavor:" + caller.AuthFlavor.ToString();
        }

        private async Task<Nfs40CompoundOperationResult> HandlePutFileHandleAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            PUTFH4args? arguments = operation.opputfh;
            if (arguments?.@object?.Value is null || arguments.@object.Value.Length == 0)
            {
                return CreatePutFileHandleResult(nfsstat4.NFS4ERR_BADHANDLE);
            }

            if (arguments.@object.Value.Length > (int)Nfs40Constants.NFS4_FHSIZE)
            {
                return CreatePutFileHandleResult(nfsstat4.NFS4ERR_BADHANDLE);
            }

            try
            {
                Nfs40CompoundResolvedHandle resolvedHandle =
                    await ResolveExistingFileHandleAsync(arguments.@object.Value, cancellationToken).ConfigureAwait(false);
                state.SetCurrentHandle(resolvedHandle);
                return CreatePutFileHandleResult(nfsstat4.NFS4_OK);
            }
            catch (FileNotFoundException)
            {
                return CreatePutFileHandleResult(nfsstat4.NFS4ERR_STALE);
            }
            catch (InvalidDataException)
            {
                return CreatePutFileHandleResult(nfsstat4.NFS4ERR_BADHANDLE);
            }
        }

        private async Task<Nfs40CompoundOperationResult> HandlePutPublicFileHandleAsync(
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            return await HandleNamespaceRootFileHandleAsync(
                state,
                CreatePutPublicFileHandleResult,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<Nfs40CompoundOperationResult> HandlePutRootFileHandleAsync(
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            return await HandleNamespaceRootFileHandleAsync(
                state,
                CreatePutRootFileHandleResult,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<Nfs40CompoundOperationResult> HandleNamespaceRootFileHandleAsync(
            Nfs40CompoundState state,
            Func<nfsstat4, Nfs40CompoundOperationResult> createResult,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> exports =
                await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            if (exports.Count == 0)
            {
                return createResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            OpenNfsExportDefinition rootExport = SelectRootExport(exports);
            Nfs40CompoundResolvedHandle resolvedHandle =
                await CreateResolvedHandleAsync(
                    new NfsFileHandleTarget(rootExport.ExportPath, rootExport.SourcePath),
                    cancellationToken).ConfigureAwait(false);
            state.SetCurrentHandle(resolvedHandle);
            return createResult(nfsstat4.NFS4_OK);
        }

        private async Task<Nfs40CompoundOperationResult> HandleWriteAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            WRITE4args? arguments = operation.opwrite;
            if (arguments?.stateid?.other is null || arguments.offset is null || arguments.stable is null || arguments.data is null)
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateWriteResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_ISDIR);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateWriteResult(
                    IsUnsupportedObject(refreshedHandle.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            string fileKey = BuildOpenFileKey(refreshedHandle);
            nfsstat4 stateStatus = _stateManager.ValidateIoState(arguments.stateid, fileKey, write: true);
            if (stateStatus == nfsstat4.NFS4_OK || stateStatus == nfsstat4.NFS4ERR_LOCKED)
            {
                // RFC 7530 9.6.2: NFS4ERR_GRACE for a conflict with reclaimable state comes before NFS4ERR_LOCKED.
                nfsstat4 graceStatus = await _stateManager.CheckGraceIoAsync(
                    arguments.stateid, fileKey, NfsStateIoKind.Write, arguments.offset!.Value, Math.Max(1UL, (ulong)(arguments.data?.Length ?? 0)), cancellationToken).ConfigureAwait(false);
                if (graceStatus != nfsstat4.NFS4_OK)
                {
                    stateStatus = graceStatus;
                }
            }

            if (stateStatus != nfsstat4.NFS4_OK)
            {
                return CreateWriteResult(stateStatus);
            }

            // RFC 7530 10.4.1 and 16.36: a WRITE that conflicts with another client's delegation (a special stateid, or
            // the stateid of another client) waits for the recall.
            state.LastClientId = _stateManager.GetStateIdClient(arguments.stateid);
            if (await RecallConflictingDelegationsAsync(fileKey, refreshedHandle.Target, arguments.stateid, false, NfsDelegationRecallReason.Write, cancellationToken).ConfigureAwait(false))
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_DELAY);
            }

            if (!TryMapWriteStability(arguments.stable, out NfsWriteStability requestedStability))
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_INVAL);
            }

            // RFC 7530 16.36.4: the server may write fewer bytes than requested and reports the count it wrote. Data past
            // maxwrite is not written.
            byte[] requestedData = arguments.data!;
            ReadOnlyMemory<byte> accepted = requestedData.Length > _server.Settings.MaximumIoSize
                ? requestedData.AsMemory(0, _server.Settings.MaximumIoSize)
                : requestedData;
            NfsWriteFileResponse writeResponse;
            try
            {
                writeResponse =
                    await _server.Settings.InstrumentedFileSystem.WriteFileAsync(
                        new NfsWriteFileRequest(
                            refreshedHandle.Target.SourcePath,
                            arguments.offset.Value,
                            accepted,
                            requestedStability,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException
                || exception is IOException
                || exception is NotSupportedException
                || exception is DirectoryNotFoundException
                || exception is FileNotFoundException
                || exception is PathTooLongException
                || exception is ArgumentException
                || exception is OverflowException)
            {
                return CreateWriteResult(Nfs40MutationSupport.MapWriteException(exception));
            }

            if (!writeResponse.PathInfo.Exists)
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_STALE);
            }

            if (writeResponse.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateWriteResult(nfsstat4.NFS4ERR_ISDIR);
            }

            if (writeResponse.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateWriteResult(
                    IsUnsupportedObject(writeResponse.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            return CreateWriteResult(
                nfsstat4.NFS4_OK,
                new WRITE4resok
                {
                    count = new count4
                    {
                        Value = writeResponse.BytesWritten,
                    },
                    committed = MapWriteStability(writeResponse.CommittedStability),
                    writeverf = CreateWriteVerifier(_writeState.GetWriteVerifierBytes()),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleReadAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            READ4args? arguments = operation.opread;
            if (arguments?.count is null || arguments.offset is null || arguments.stateid?.other is null)
            {
                return CreateReadResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateReadResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateReadResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind == NfsPathKind.Directory)
            {
                return CreateReadResult(nfsstat4.NFS4ERR_ISDIR);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.File)
            {
                return CreateReadResult(
                    IsUnsupportedObject(refreshedHandle.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            // RFC 7530 9.1.4.4 and 9.1.6: READ validates its stateid like WRITE does.
            string readFileKey = BuildOpenFileKey(refreshedHandle);
            nfsstat4 readStateStatus = _stateManager.ValidateIoState(arguments.stateid, readFileKey, write: false);
            if (readStateStatus != nfsstat4.NFS4_OK && readStateStatus != nfsstat4.NFS4ERR_LOCKED)
            {
                return CreateReadResult(readStateStatus);
            }

            // RFC 7530 9.6.2: NFS4ERR_GRACE for a conflict with reclaimable state comes before NFS4ERR_LOCKED.
            nfsstat4 graceStatus = await _stateManager.CheckGraceIoAsync(
                arguments.stateid, readFileKey, NfsStateIoKind.Read, arguments.offset.Value, Math.Max(1UL, arguments.count.Value), cancellationToken).ConfigureAwait(false);
            if (graceStatus != nfsstat4.NFS4_OK || readStateStatus != nfsstat4.NFS4_OK)
            {
                return CreateReadResult(graceStatus != nfsstat4.NFS4_OK ? graceStatus : readStateStatus);
            }

            // RFC 7530 10.4.1: a READ by another client (a special stateid) conflicts with a write delegation only.
            state.LastClientId = _stateManager.GetStateIdClient(arguments.stateid);
            if (await RecallConflictingDelegationsAsync(readFileKey, refreshedHandle.Target, arguments.stateid, true, NfsDelegationRecallReason.Read, cancellationToken).ConfigureAwait(false))
            {
                return CreateReadResult(nfsstat4.NFS4ERR_DELAY);
            }

            // RFC 7530 16.23.4: the server may return fewer bytes than count. A count above maxread is clamped before the
            // host is called, so no buffer is ever sized by the client's count.
            uint count = Math.Min(arguments.count.Value, (uint)_server.Settings.MaximumIoSize);
            NfsReadFileResponse readResponse =
                await _server.Settings.InstrumentedFileSystem.ReadFileAsync(
                    new NfsReadFileRequest(
                        refreshedHandle.Target.SourcePath,
                        arguments.offset.Value,
                        count,
                        cancellationToken)).ConfigureAwait(false);

            if (!readResponse.Found)
            {
                return CreateReadResult(nfsstat4.NFS4ERR_STALE);
            }

            ReadOnlyMemory<byte> returned = readResponse.Data;
            bool endOfFile = readResponse.EndOfFile;
            if (returned.Length > count)
            {
                // A host that returns more than was asked for must not push the reply past maxread.
                returned = returned.Slice(0, (int)count);
                endOfFile = false;
            }

            byte[] data = returned.ToArray();
            return CreateReadResult(
                nfsstat4.NFS4_OK,
                new READ4resok
                {
                    eof = endOfFile,
                    data = data,
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleReadDirectoryAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            READDIR4args? arguments = operation.opreaddir;
            if (arguments?.cookieverf?.Value is null || arguments.maxcount is null)
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateReadDirectoryResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateReadDirectoryResult(
                    IsUnsupportedObject(refreshedHandle.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_NOTDIR);
            }

            ulong requestedCookie = Nfs40DirectoryListingSupport.ReadCookie(arguments.cookie);
            if (requestedCookie == 1UL || requestedCookie == 2UL)
            {
                // RFC 7530 16.24.4: cookies 1 and 2 are reserved and never returned, so a client cannot hold one.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_BAD_COOKIE);
            }

            if (Nfs40AttributeEncoder.RequestsWriteOnlyAttribute(arguments.attr_request))
            {
                // RFC 7530 5.5 and 16.24.4: a write-only attribute cannot be read, so asking for one is NFS4ERR_INVAL.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_INVAL);
            }

            try
            {
                if (_server.Settings.InstrumentedDirectoryPaging is not null)
                {
                    return await ReadDirectoryPageAsync(arguments, refreshedHandle, requestedCookie, cancellationToken).ConfigureAwait(false);
                }

                return await ReadWholeDirectoryAsync(arguments, refreshedHandle, requestedCookie, cancellationToken).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // RFC 7530 16.24.4: a directory the caller may not read (mode 000) is NFS4ERR_ACCESS.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_ACCESS);
            }
        }

        private async Task<Nfs40CompoundOperationResult> ReadWholeDirectoryAsync(
            READDIR4args arguments,
            Nfs40CompoundResolvedHandle refreshedHandle,
            ulong requestedCookie,
            CancellationToken cancellationToken)
        {
            NfsReadDirectoryResponse directoryResponse =
                await _server.Settings.InstrumentedFileSystem.ReadDirectoryAsync(
                    new NfsReadDirectoryRequest(
                        refreshedHandle.Target.SourcePath,
                        cancellationToken)).ConfigureAwait(false);

            IReadOnlyList<NfsDirectoryEntryInfo> directoryEntries = directoryResponse.Entries;
            byte[] currentVerifier = Nfs40DirectoryListingSupport.CreateCookieVerifier(
                refreshedHandle.Target.SourcePath,
                directoryEntries);
            byte[] suppliedVerifier = Nfs40DirectoryListingSupport.ReadCookieVerifier(arguments.cookieverf);

            if (requestedCookie != 0UL
                && !suppliedVerifier.AsSpan().SequenceEqual(currentVerifier))
            {
                // RFC 7530 16.24.4: a cookie verifier that no longer matches the directory is NFS4ERR_NOT_SAME.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_NOT_SAME);
            }

            // Entry i carries cookie i + 3: RFC 7530 16.24.4 reserves 0, 1 and 2. A cookie resumes after its entry.
            ulong startPosition = requestedCookie == 0UL ? 0UL : requestedCookie - Nfs40DirectoryListingSupport.FirstEntryCookie + 1UL;
            if (!Nfs40DirectoryListingSupport.IsCookieValid(
                startPosition,
                suppliedVerifier,
                currentVerifier,
                directoryEntries.Count))
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_BAD_COOKIE);
            }

            // RFC 7530 16.24.4: maxcount bounds the READDIR4resok; the server may return less, so it is also held to the
            // server's own transfer maximum.
            uint maximumCount = Math.Min(arguments.maxcount!.Value, (uint)_server.Settings.MaximumIoSize);
            READDIR4res emptyResult = CreateReadDirectorySuccessResult(
                currentVerifier,
                new List<entry4>(),
                eof: startPosition >= (ulong)directoryEntries.Count);

            if (maximumCount < Nfs40DirectoryListingSupport.MeasureReadDirectoryLength(emptyResult))
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_TOOSMALL);
            }

            // Each entry is measured once and added to the running total, so the cost is linear in the entries returned.
            List<entry4> selectedEntries = new List<entry4>();
            long encodedLength = Nfs40DirectoryListingSupport.MeasureReadDirectoryLength(emptyResult);
            bool eof = true;
            int startIndex = checked((int)startPosition);

            for (int index = startIndex; index < directoryEntries.Count; index++)
            {
                entry4 candidateEntry =
                    await CreateDirectoryEntryAsync(
                        refreshedHandle.Target.ExportPath,
                        arguments.attr_request,
                        directoryEntries[index],
                        (ulong)index + Nfs40DirectoryListingSupport.FirstEntryCookie,
                        cancellationToken).ConfigureAwait(false);
                long entryLength = Nfs40DirectoryListingSupport.MeasureEntryLength(candidateEntry);
                if (encodedLength + entryLength > maximumCount)
                {
                    eof = false;
                    if (selectedEntries.Count == 0)
                    {
                        // RFC 7530 16.24.4: NFS4ERR_TOOSMALL when not even one entry fits in maxcount.
                        return CreateReadDirectoryResult(nfsstat4.NFS4ERR_TOOSMALL);
                    }

                    break;
                }

                encodedLength += entryLength;
                selectedEntries.Add(candidateEntry);
            }

            if (startPosition >= (ulong)directoryEntries.Count)
            {
                eof = true;
            }

            return CreateReadDirectoryResult(
                nfsstat4.NFS4_OK,
                new READDIR4resok
                {
                    cookieverf = new verifier4
                    {
                        Value = currentVerifier,
                    },
                    reply = new dirlist4
                    {
                        entries = Nfs40DirectoryListingSupport.BuildEntryList(selectedEntries),
                        eof = eof,
                    },
                });
        }

        private async Task<Nfs40CompoundOperationResult> ReadDirectoryPageAsync(
            READDIR4args arguments,
            Nfs40CompoundResolvedHandle directoryHandle,
            ulong requestedCookie,
            CancellationToken cancellationToken)
        {
            uint maximumCount = Math.Min(arguments.maxcount!.Value, (uint)_server.Settings.MaximumIoSize);
            uint directoryCount = arguments.dircount?.Value ?? 0U;
            ulong suppliedVerifier = NfsDirectoryPagingSupport.ReadVerifier(
                Nfs40DirectoryListingSupport.ReadCookieVerifier(arguments.cookieverf));
            NfsReadDirectoryPageResponse page = await NfsDirectoryPagingSupport.ReadPageAsync(
                _server.Settings.InstrumentedDirectoryPaging!,
                directoryHandle.Target.SourcePath,
                requestedCookie,
                suppliedVerifier,
                directoryCount > 0U ? Math.Min(directoryCount, maximumCount) : maximumCount,
                maximumCount,
                cancellationToken).ConfigureAwait(false);
            if (page.Status == NfsReadDirectoryPageStatus.StaleCookieVerifier)
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_NOT_SAME);
            }

            if (page.Status != NfsReadDirectoryPageStatus.Ok)
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_BAD_COOKIE);
            }

            byte[] currentVerifier = NfsDirectoryPagingSupport.WriteVerifier(page.CookieVerifier);
            int emptyLength = Nfs40DirectoryListingSupport.MeasureReadDirectoryLength(
                CreateReadDirectorySuccessResult(currentVerifier, new List<entry4>(), page.EndOfDirectory));
            if (maximumCount < emptyLength)
            {
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_TOOSMALL);
            }

            List<entry4> selectedEntries = new List<entry4>();
            long encodedLength = emptyLength;
            for (int index = 0; index < page.Entries.Count; index++)
            {
                NfsDirectoryPageEntry pageEntry = page.Entries[index];
                entry4 entry = await CreateDirectoryEntryAsync(
                    directoryHandle.Target.ExportPath,
                    arguments.attr_request,
                    new NfsDirectoryEntryInfo(pageEntry.Name, pageEntry.PathInfo),
                    pageEntry.Cookie,
                    cancellationToken).ConfigureAwait(false);
                long entryLength = Nfs40DirectoryListingSupport.MeasureEntryLength(entry);
                if (encodedLength + entryLength > maximumCount)
                {
                    break;
                }

                encodedLength += entryLength;
                selectedEntries.Add(entry);
            }

            if (selectedEntries.Count == 0 && page.Entries.Count > 0)
            {
                // RFC 7530 16.24.4: NFS4ERR_TOOSMALL when not even one entry fits in maxcount.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_TOOSMALL);
            }

            if (selectedEntries.Count == 0 && !page.EndOfDirectory)
            {
                // A page with no entries that is not the end would make the client loop forever.
                return CreateReadDirectoryResult(nfsstat4.NFS4ERR_SERVERFAULT);
            }

            return CreateReadDirectoryResult(
                nfsstat4.NFS4_OK,
                new READDIR4resok
                {
                    cookieverf = new verifier4
                    {
                        Value = currentVerifier,
                    },
                    reply = new dirlist4
                    {
                        entries = Nfs40DirectoryListingSupport.BuildEntryList(selectedEntries),
                        eof = page.EndOfDirectory && selectedEntries.Count == page.Entries.Count,
                    },
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleReadLinkAsync(
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateReadLinkResult(refreshStatus);
            }

            if (refreshedHandle.PathInfo.Kind != NfsPathKind.SymbolicLink)
            {
                return CreateReadLinkResult(
                    IsUnsupportedObject(refreshedHandle.PathInfo)
                        ? nfsstat4.NFS4ERR_NOTSUPP
                        : nfsstat4.NFS4ERR_INVAL);
            }

            NfsReadSymbolicLinkResponse readResponse;
            try
            {
                readResponse =
                    await _server.Settings.InstrumentedFileSystem.ReadSymbolicLinkAsync(
                        new NfsReadSymbolicLinkRequest(
                            refreshedHandle.Target.SourcePath,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_ACCESS);
            }
            catch (IOException)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_IO);
            }
            catch (NotSupportedException)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_NOTSUPP);
            }
            catch (ArgumentException)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_INVAL);
            }

            if (!readResponse.PathInfo.Exists)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_STALE);
            }

            if (readResponse.PathInfo.Kind != NfsPathKind.SymbolicLink)
            {
                return CreateReadLinkResult(nfsstat4.NFS4ERR_INVAL);
            }

            return CreateReadLinkResult(
                nfsstat4.NFS4_OK,
                new READLINK4resok
                {
                    link = new linktext4
                    {
                        Value = Encoding.UTF8.GetBytes(readResponse.TargetPath),
                    },
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleRemoveAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            REMOVE4args? arguments = operation.opremove;
            if (arguments is null)
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedDirectory, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedDirectory is null)
            {
                return CreateRemoveResult(refreshStatus);
            }

            if (IsUnsupportedObject(refreshedDirectory.PathInfo))
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (refreshedDirectory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.target, out string entryName, out nfsstat4 nameStatus))
            {
                return CreateRemoveResult(nameStatus);
            }

            NfsPathInfo childPathInfo =
                await LookupChildPathInfoAsync(refreshedDirectory.Target, entryName, cancellationToken).ConfigureAwait(false);
            if (!childPathInfo.Exists)
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOENT);
            }

            if (IsUnsupportedObject(childPathInfo))
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (childPathInfo.Kind == NfsPathKind.Directory
                && !await NfsNamespaceSupport.IsDirectoryEmptyAsync(_server, childPathInfo.Path, cancellationToken).ConfigureAwait(false))
            {
                // RFC 7530 13.1.4.10: removing a directory that is not empty is NFS4ERR_NOTEMPTY.
                return CreateRemoveResult(nfsstat4.NFS4ERR_NOTEMPTY);
            }

            // RFC 7530 10.4.4 and 16.25.4: removing a delegated file recalls its delegations first.
            if (await RecallForEntryAsync(refreshedDirectory.Target.ExportPath, childPathInfo, NfsDelegationRecallReason.Remove, cancellationToken).ConfigureAwait(false))
            {
                return CreateRemoveResult(nfsstat4.NFS4ERR_DELAY);
            }

            NfsPathInfo beforeDirectoryPathInfo = refreshedDirectory.PathInfo;

            try
            {
                await _server.Settings.InstrumentedFileSystem.DeletePathAsync(
                    new NfsDeletePathRequest(
                        refreshedDirectory.Target.SourcePath,
                        entryName,
                        childPathInfo.Kind,
                        cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException
                || exception is IOException
                || exception is NotSupportedException
                || exception is DirectoryNotFoundException
                || exception is FileNotFoundException
                || exception is PathTooLongException)
            {
                return CreateRemoveResult(Nfs40MutationSupport.MapDeleteException(exception));
            }

            NfsPathInfo afterDirectoryPathInfo =
                await GetPathInfoAsync(refreshedDirectory.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            state.SetCurrentHandle(
                new Nfs40CompoundResolvedHandle(
                    refreshedDirectory.FileHandle,
                    refreshedDirectory.Target,
                    afterDirectoryPathInfo));

            return CreateRemoveResult(
                nfsstat4.NFS4_OK,
                new REMOVE4resok
                {
                    cinfo = Nfs40MutationSupport.CreateChangeInfo(beforeDirectoryPathInfo, afterDirectoryPathInfo),
                });
        }

        private async Task<Nfs40CompoundOperationResult> HandleRenameAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            RENAME4args? arguments = operation.oprename;
            if (arguments is null)
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetSavedHandle(out Nfs40CompoundResolvedHandle? savedHandle)
                || !state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedSourceDirectory, nfsstat4 sourceRefreshStatus) =
                await TryRefreshResolvedHandleAsync(savedHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedSourceDirectory is null)
            {
                return CreateRenameResult(sourceRefreshStatus);
            }

            (Nfs40CompoundResolvedHandle? refreshedTargetDirectory, nfsstat4 targetRefreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedTargetDirectory is null)
            {
                return CreateRenameResult(targetRefreshStatus);
            }

            if (IsUnsupportedObject(refreshedSourceDirectory.PathInfo)
                || IsUnsupportedObject(refreshedTargetDirectory.PathInfo))
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            if (refreshedSourceDirectory.PathInfo.Kind != NfsPathKind.Directory
                || refreshedTargetDirectory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOTDIR);
            }

            if (!string.Equals(
                refreshedSourceDirectory.Target.ExportPath,
                refreshedTargetDirectory.Target.ExportPath,
                StringComparison.Ordinal))
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_XDEV);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.oldname, out string oldName, out nfsstat4 oldNameStatus))
            {
                return CreateRenameResult(oldNameStatus);
            }

            if (!Nfs40MutationSupport.TryReadComponent(arguments.newname, out string newName, out nfsstat4 newNameStatus))
            {
                return CreateRenameResult(newNameStatus);
            }

            NfsPathInfo sourceChildPathInfo =
                await LookupChildPathInfoAsync(refreshedSourceDirectory.Target, oldName, cancellationToken).ConfigureAwait(false);
            if (!sourceChildPathInfo.Exists)
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOENT);
            }

            if (IsUnsupportedObject(sourceChildPathInfo))
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            bool opaqueIdentity = _server.Settings.UsesOpaqueIdentity;
            string? destinationSourcePath = null;
            if (opaqueIdentity)
            {
                if (sourceChildPathInfo.Kind == NfsPathKind.Directory)
                {
                    OpenNfsExportDefinition? renameExport = await NfsNamespaceSupport.FindExportAsync(
                        _server,
                        refreshedTargetDirectory.Target.ExportPath,
                        cancellationToken).ConfigureAwait(false);
                    if (renameExport is null)
                    {
                        return CreateRenameResult(nfsstat4.NFS4ERR_STALE);
                    }

                    if (await NfsNamespaceSupport.IsSameOrBeneathAsync(
                        _server,
                        renameExport,
                        refreshedTargetDirectory.Target.SourcePath,
                        sourceChildPathInfo.Path,
                        cancellationToken).ConfigureAwait(false))
                    {
                        return CreateRenameResult(nfsstat4.NFS4ERR_INVAL);
                    }
                }
            }
            else
            {
                destinationSourcePath = OpenNFS.Server.Internal.NfsSourcePath.Combine(refreshedTargetDirectory.Target.SourcePath, newName);
                if (sourceChildPathInfo.Kind == NfsPathKind.Directory
                    && Nfs40MutationSupport.IsDescendantPath(destinationSourcePath, sourceChildPathInfo.Path))
                {
                    return CreateRenameResult(nfsstat4.NFS4ERR_INVAL);
                }
            }

            NfsPathInfo destinationChildPathInfo =
                await LookupChildPathInfoAsync(refreshedTargetDirectory.Target, newName, cancellationToken).ConfigureAwait(false);
            if (IsUnsupportedObject(destinationChildPathInfo))
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_NOTSUPP);
            }

            bool renamesToItself = opaqueIdentity
                ? (NfsObjectIdentitySupport.IsSameObject(refreshedSourceDirectory.Target.SourcePath, refreshedTargetDirectory.Target.SourcePath)
                    && string.Equals(oldName, newName, StringComparison.Ordinal))
                    || (destinationChildPathInfo.Exists
                        && NfsObjectIdentitySupport.IsSameObject(sourceChildPathInfo.Path, destinationChildPathInfo.Path))
                : Nfs40MutationSupport.IsSamePath(sourceChildPathInfo.Path, destinationSourcePath!);
            if (renamesToItself)
            {
                return CreateRenameResult(
                    nfsstat4.NFS4_OK,
                    new RENAME4resok
                    {
                        source_cinfo = Nfs40MutationSupport.CreateChangeInfo(
                            refreshedSourceDirectory.PathInfo,
                            refreshedSourceDirectory.PathInfo),
                        target_cinfo = Nfs40MutationSupport.CreateChangeInfo(
                            refreshedTargetDirectory.PathInfo,
                            refreshedTargetDirectory.PathInfo),
                    });
            }

            if (destinationChildPathInfo.Exists)
            {
                bool sourceIsDirectory = sourceChildPathInfo.Kind == NfsPathKind.Directory;
                bool destinationIsDirectory = destinationChildPathInfo.Kind == NfsPathKind.Directory;
                if (sourceIsDirectory != destinationIsDirectory)
                {
                    return CreateRenameResult(nfsstat4.NFS4ERR_EXIST);
                }

                if (destinationIsDirectory)
                {
                    bool empty;
                    try
                    {
                        empty = await NfsNamespaceSupport.IsDirectoryEmptyAsync(_server, destinationChildPathInfo.Path, cancellationToken).ConfigureAwait(false);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return CreateRenameResult(nfsstat4.NFS4ERR_ACCESS);
                    }
                    catch (System.IO.IOException)
                    {
                        return CreateRenameResult(nfsstat4.NFS4ERR_IO);
                    }

                    if (!empty)
                    {
                        return CreateRenameResult(nfsstat4.NFS4ERR_EXIST);
                    }
                }
            }

            // RFC 7530 10.4.4 and 16.26.4: renaming a delegated file, or renaming over one, recalls its delegations first.
            bool renameSourceDelayed = await RecallForEntryAsync(refreshedSourceDirectory.Target.ExportPath, sourceChildPathInfo, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
            bool renameTargetDelayed = await RecallForEntryAsync(refreshedTargetDirectory.Target.ExportPath, destinationChildPathInfo, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
            if (renameSourceDelayed || renameTargetDelayed)
            {
                return CreateRenameResult(nfsstat4.NFS4ERR_DELAY);
            }

            NfsPathInfo beforeSourceDirectoryPathInfo = refreshedSourceDirectory.PathInfo;
            NfsPathInfo beforeTargetDirectoryPathInfo = refreshedTargetDirectory.PathInfo;

            try
            {
                await _server.Settings.InstrumentedFileSystem.RenamePathAsync(
                    new NfsRenamePathRequest(
                        refreshedSourceDirectory.Target.SourcePath,
                        oldName,
                        refreshedTargetDirectory.Target.SourcePath,
                        newName,
                        sourceChildPathInfo.Kind,
                        replaceExistingDestination: destinationChildPathInfo.Exists,
                        cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException
                || exception is IOException
                || exception is NotSupportedException
                || exception is DirectoryNotFoundException
                || exception is FileNotFoundException
                || exception is PathTooLongException)
            {
                return CreateRenameResult(Nfs40MutationSupport.MapRenameException(exception));
            }

            NfsPathInfo afterSourceDirectoryPathInfo =
                await GetPathInfoAsync(refreshedSourceDirectory.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            NfsPathInfo afterTargetDirectoryPathInfo =
                await GetPathInfoAsync(refreshedTargetDirectory.Target.SourcePath, cancellationToken).ConfigureAwait(false);

            state.SetCurrentHandle(
                new Nfs40CompoundResolvedHandle(
                    refreshedTargetDirectory.FileHandle,
                    refreshedTargetDirectory.Target,
                    afterTargetDirectoryPathInfo));

            return CreateRenameResult(
                nfsstat4.NFS4_OK,
                new RENAME4resok
                {
                    source_cinfo = Nfs40MutationSupport.CreateChangeInfo(
                        beforeSourceDirectoryPathInfo,
                        afterSourceDirectoryPathInfo),
                    target_cinfo = Nfs40MutationSupport.CreateChangeInfo(
                        beforeTargetDirectoryPathInfo,
                        afterTargetDirectoryPathInfo),
                });
        }

        private Nfs40CompoundOperationResult HandleRestoreFileHandle(Nfs40CompoundState state)
        {
            if (!state.TryRestoreSavedHandle(out _))
            {
                return CreateRestoreFileHandleResult(nfsstat4.NFS4ERR_RESTOREFH);
            }

            return CreateRestoreFileHandleResult(nfsstat4.NFS4_OK);
        }

        private Nfs40CompoundOperationResult HandleSaveFileHandle(Nfs40CompoundState state)
        {
            if (!state.SaveCurrentHandle())
            {
                return CreateSaveFileHandleResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            return CreateSaveFileHandleResult(nfsstat4.NFS4_OK);
        }

        private static NfsSpecialFileKind MapSpecialFileKind(nfs_ftype4 type)
        {
            return type switch
            {
                nfs_ftype4.NF4FIFO => NfsSpecialFileKind.Fifo,
                nfs_ftype4.NF4SOCK => NfsSpecialFileKind.Socket,
                nfs_ftype4.NF4CHR => NfsSpecialFileKind.CharacterDevice,
                _ => NfsSpecialFileKind.BlockDevice,
            };
        }

        private static bool IsUnsupportedObject(NfsPathInfo pathInfo)
        {
            // A host object of another kind is refused unless the host reports it as a special file, which the server
            // serves as a non-directory, non-regular object (RFC 7530 5.8.1.2).
            return pathInfo.Kind == NfsPathKind.Other && !pathInfo.SpecialFileKind.HasValue;
        }

        private static nfsstat4 ValidateLockableFile(NfsPathInfo pathInfo)
        {
            if (IsUnsupportedObject(pathInfo))
            {
                return nfsstat4.NFS4ERR_NOTSUPP;
            }

            return pathInfo.Kind switch
            {
                NfsPathKind.File => nfsstat4.NFS4_OK,
                NfsPathKind.Directory => nfsstat4.NFS4ERR_ISDIR,
                _ => nfsstat4.NFS4ERR_INVAL,
            };
        }

        private static verifier4 CreateWriteVerifier(byte[] writeVerifierBytes)
        {
            ArgumentNullException.ThrowIfNull(writeVerifierBytes);

            return new verifier4
            {
                Value = writeVerifierBytes.AsSpan().ToArray(),
            };
        }

        private static stable_how4 MapWriteStability(NfsWriteStability stability)
        {
            return stability switch
            {
                NfsWriteStability.Unstable => stable_how4.UNSTABLE4,
                NfsWriteStability.DataSync => stable_how4.DATA_SYNC4,
                _ => stable_how4.FILE_SYNC4,
            };
        }

        private static bool TryMapWriteStability(stable_how4? value, out NfsWriteStability stability)
        {
            stability = NfsWriteStability.Unstable;
            if (!value.HasValue)
            {
                return false;
            }

            switch (value.Value)
            {
                case stable_how4.UNSTABLE4:
                    stability = NfsWriteStability.Unstable;
                    return true;
                case stable_how4.DATA_SYNC4:
                    stability = NfsWriteStability.DataSync;
                    return true;
                case stable_how4.FILE_SYNC4:
                    stability = NfsWriteStability.FileSync;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryMapLockType(
            nfs_lock_type4? value,
            out nfs_lock_type4 protocolLockType,
            out bool exclusive,
            out bool block,
            out nfsstat4 status)
        {
            protocolLockType = default;
            exclusive = false;
            block = false;
            status = nfsstat4.NFS4_OK;

            if (!value.HasValue)
            {
                status = nfsstat4.NFS4ERR_BADXDR;
                return false;
            }

            protocolLockType = value.Value;
            switch (value.Value)
            {
                case nfs_lock_type4.READ_LT:
                    return true;
                case nfs_lock_type4.WRITE_LT:
                    exclusive = true;
                    return true;
                case nfs_lock_type4.READW_LT:
                    block = true;
                    return true;
                case nfs_lock_type4.WRITEW_LT:
                    exclusive = true;
                    block = true;
                    return true;
                default:
                    status = nfsstat4.NFS4ERR_BADXDR;
                    return false;
            }
        }

        private static NfsLockRequest CreateHostLockRequest(
            NfsLockOperation operation,
            NfsFileHandleTarget target,
            ulong clientId,
            byte[] ownerBytes,
            ulong offset,
            ulong length,
            bool exclusive,
            bool block,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            return new NfsLockRequest(
                operation,
                target,
                new NfsLockOwner(
                    "nfs4:" + clientId.ToString(),
                    CreateHostLockOwnerHandle(clientId, ownerBytes),
                    processId: 0),
                new NfsLockRange(offset, length),
                exclusive,
                block,
                reclaim,
                state: 0,
                cancellationToken);
        }

        private static byte[] CreateHostLockOwnerHandle(ulong clientId, byte[] ownerBytes)
        {
            byte[] handle = new byte[8 + ownerBytes.Length];
            BinaryPrimitives.WriteUInt64BigEndian(handle.AsSpan(0, 8), clientId);
            ownerBytes.AsSpan().CopyTo(handle.AsSpan(8));
            return handle;
        }

        private static nfsstat4 MapLockDisposition(NfsLockDisposition disposition)
        {
            return disposition switch
            {
                NfsLockDisposition.Granted => nfsstat4.NFS4_OK,
                NfsLockDisposition.Denied => nfsstat4.NFS4ERR_DENIED,
                NfsLockDisposition.DeniedNoLocks => nfsstat4.NFS4ERR_RESOURCE,
                // RFC 7530 9.4: a blocking request that cannot be granted is refused like any other; the client polls.
                NfsLockDisposition.Blocked => nfsstat4.NFS4ERR_DENIED,
                NfsLockDisposition.DeniedGracePeriod => nfsstat4.NFS4ERR_GRACE,
                NfsLockDisposition.ReadOnlyFileSystem => nfsstat4.NFS4ERR_ROFS,
                NfsLockDisposition.StaleFileHandle => nfsstat4.NFS4ERR_STALE,
                NfsLockDisposition.FileTooLarge => nfsstat4.NFS4ERR_FBIG,
                _ => nfsstat4.NFS4ERR_SERVERFAULT,
            };
        }

        private static LOCK4denied CreateDeniedLock(NfsLockConflict? conflict, ulong offset, ulong length, nfs_lock_type4 protocolLockType)
        {
            if (conflict is null)
            {
                // RFC 7530 16.10.4: without exact conflict details, echo the requested range.
                return new LOCK4denied
                {
                    offset = new offset4 { Value = offset },
                    length = new length4 { Value = length },
                    locktype = protocolLockType,
                    owner = new lock_owner4 { clientid = new clientid4(), owner = Array.Empty<byte>() },
                };
            }

            (ulong clientId, byte[] ownerBytes) = NfsLockHolderDescription.Create(conflict.Owner);

            return new LOCK4denied
            {
                offset = new offset4
                {
                    Value = conflict.Range.Offset,
                },
                length = new length4
                {
                    Value = conflict.Range.Length,
                },
                locktype = conflict.Exclusive ? nfs_lock_type4.WRITE_LT : nfs_lock_type4.READ_LT,
                owner = new lock_owner4
                {
                    clientid = new clientid4
                    {
                        Value = clientId,
                    },
                    owner = ownerBytes,
                },
            };
        }

        private string BuildOpenFileKey(Nfs40CompoundResolvedHandle handle)
        {
            return Nfs40CompoundFileKeySupport.BuildOpenFileKey(_server.Settings.UsesOpaqueIdentity, handle.Target, handle.PathInfo);
        }

        private static open_delegation4 CreateNoDelegation()
        {
            return new open_delegation4
            {
                delegation_type = open_delegation_type4.OPEN_DELEGATE_NONE,
            };
        }

        private static open_delegation4 CreateDelegation(Nfs40DelegationState delegationState)
        {
            return delegationState.DelegationKind switch
            {
                NfsDelegationKind.Read => new open_delegation4
                {
                    delegation_type = open_delegation_type4.OPEN_DELEGATE_READ,
                    read = new open_read_delegation4
                    {
                        stateid = delegationState.StateId,
                        recall = delegationState.RecallRequested,
                        permissions = CreateDelegationPermissionsAce(),
                    },
                },
                NfsDelegationKind.Write => new open_delegation4
                {
                    delegation_type = open_delegation_type4.OPEN_DELEGATE_WRITE,
                    write = new open_write_delegation4
                    {
                        stateid = delegationState.StateId,
                        recall = delegationState.RecallRequested,
                        space_limit = new nfs_space_limit4
                        {
                            limitby = limit_by4.NFS_LIMIT_SIZE,
                            filesize = ulong.MaxValue,
                        },
                        permissions = CreateDelegationPermissionsAce(),
                    },
                },
                _ => CreateNoDelegation(),
            };
        }

        // RFC 7530 10.4 and 16.16.5: the ACE names who may access the file without an ACCESS check at the server. An empty
        // ACE (no access, no principal) grants nothing, so the client keeps asking the server, which enforces the export's
        // access control.
        private static nfsace4 CreateDelegationPermissionsAce()
        {
            return new nfsace4
            {
                type = new acetype4
                {
                    Value = (uint)Nfs40Constants.ACE4_ACCESS_ALLOWED_ACE_TYPE,
                },
                flag = new aceflag4
                {
                    Value = 0U,
                },
                access_mask = new acemask4
                {
                    Value = 0U,
                },
                who = new utf8str_mixed
                {
                    Value = new utf8string
                    {
                        Value = Array.Empty<byte>(),
                    },
                },
            };
        }

        private secinfo4[] CreateSupportedSecurityInfos()
        {
            // RFC 7530 Section 16.31.4: the flavors the server accepts, in order of preference; the Kerberos V5 triples
            // (Section 3.2.1.1) only when an RPCSEC_GSS mechanism is registered.
            List<secinfo4> flavors = new List<secinfo4>();
            foreach (uint service in NfsSecurityFlavorCatalog.GetRpcSecGssServices(_server.Settings))
            {
                flavors.Add(new secinfo4
                {
                    flavor = NfsSecurityFlavorCatalog.RpcSecGssFlavor,
                    flavor_info = new rpcsec_gss_info
                    {
                        oid = new sec_oid4 { Value = NfsSecurityFlavorCatalog.GetKerberosV5Oid() },
                        qop = new qop4 { Value = 0U },
                        service = (rpc_gss_svc_t)service,
                    },
                });
            }

            flavors.Add(new secinfo4 { flavor = (uint)auth_flavor.AUTH_NONE });
            flavors.Add(new secinfo4 { flavor = (uint)auth_flavor.AUTH_SYS });
            return flavors.ToArray();
        }

        private async Task<(nfsstat4 Status, int[] AppliedAttributeIds)> ApplyCreateAttributesAsync(
            Nfs40CompoundResolvedHandle openedHandle,
            Nfs40SetAttributeUpdate update,
            bool existingFile,
            CancellationToken cancellationToken)
        {
            // RFC 7530 16.16.5: when an UNCHECKED4 create finds the file, createattrs are not used, except that a
            // size of zero truncates it.
            ulong? size = existingFile && update.Size != 0UL ? null : update.Size;
            uint? mode = existingFile ? null : update.Mode;
            DateTimeOffset? accessTimeUtc = existingFile ? null : update.AccessTimeUtc;
            DateTimeOffset? modificationTimeUtc = existingFile ? null : update.ModificationTimeUtc;
            List<int> applied = new List<int>();
            if (!existingFile)
            {
                nfsstat4 identityAndAclStatus =
                    await ApplyIdentityAndAclAsync(openedHandle, update, applied, cancellationToken).ConfigureAwait(false);
                if (identityAndAclStatus != nfsstat4.NFS4_OK)
                {
                    return (identityAndAclStatus, Array.Empty<int>());
                }
            }

            if (!size.HasValue && !mode.HasValue && !accessTimeUtc.HasValue && !modificationTimeUtc.HasValue)
            {
                applied.Sort();
                return (nfsstat4.NFS4_OK, applied.ToArray());
            }

            try
            {
                await _server.Capabilities.TrackedAttributeMutation!.SetAttributesAsync(
                    new NfsSetAttributesRequest(
                        openedHandle.Target.SourcePath,
                        openedHandle.PathInfo.Kind,
                        size: size,
                        mode: mode,
                        accessTimeUtc: accessTimeUtc,
                        modificationTimeUtc: modificationTimeUtc,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return (MapAttributeMutationException(exception), Array.Empty<int>());
            }

            if (size.HasValue)
            {
                applied.Add((int)Nfs40Constants.FATTR4_SIZE);
            }

            if (mode.HasValue)
            {
                applied.Add((int)Nfs40Constants.FATTR4_MODE);
            }

            if (accessTimeUtc.HasValue)
            {
                applied.Add((int)Nfs40Constants.FATTR4_TIME_ACCESS_SET);
            }

            if (modificationTimeUtc.HasValue)
            {
                applied.Add((int)Nfs40Constants.FATTR4_TIME_MODIFY_SET);
            }

            applied.Sort();
            return (nfsstat4.NFS4_OK, applied.ToArray());
        }

        private async Task<nfsstat4> ApplyIdentityAndAclAsync(
            Nfs40CompoundResolvedHandle handle,
            Nfs40SetAttributeUpdate update,
            List<int> appliedAttributeIds,
            CancellationToken cancellationToken)
        {
            try
            {
                if (update.HasAclUpdate)
                {
                    await _server.Capabilities.TrackedAcls!.SetAclAsync(
                        new NfsSetAclRequest(
                            handle.Target.SourcePath,
                            handle.PathInfo.Kind,
                            update.AclEntries,
                            cancellationToken)).ConfigureAwait(false);
                    appliedAttributeIds.Add((int)Nfs40Constants.FATTR4_ACL);
                }

                if (update.HasIdentityUpdate)
                {
                    _ = await _server.Capabilities.TrackedIdMapper!.SetIdentityAsync(
                        new NfsSetIdentityRequest(
                            handle.Target.SourcePath,
                            handle.PathInfo.Kind,
                            update.Owner,
                            update.OwnerGroup,
                            cancellationToken)).ConfigureAwait(false);
                    if (update.Owner is not null)
                    {
                        appliedAttributeIds.Add((int)Nfs40Constants.FATTR4_OWNER);
                    }

                    if (update.OwnerGroup is not null)
                    {
                        appliedAttributeIds.Add((int)Nfs40Constants.FATTR4_OWNER_GROUP);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return update.HasIdentityUpdate
                    ? Nfs40MutationSupport.MapIdentityException(exception)
                    : Nfs40MutationSupport.MapAclException(exception);
            }

            return nfsstat4.NFS4_OK;
        }

        private static bool HasRequestedAttributes(fattr4? attributes)
        {
            if (attributes?.attrmask?.Value is uint[] attributeMaskWords)
            {
                for (int index = 0; index < attributeMaskWords.Length; index++)
                {
                    if (attributeMaskWords[index] != 0U)
                    {
                        return true;
                    }
                }
            }

            return attributes?.attr_vals?.Value is { Length: > 0 };
        }

        private static nfsstat4 CompareVerifiedAttributes(byte[] expectedBytes, byte[] actualBytes, bool expectMatch)
        {
            bool isSame = expectedBytes.AsSpan().SequenceEqual(actualBytes);
            if (expectMatch)
            {
                return isSame ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NOT_SAME;
            }

            return isSame ? nfsstat4.NFS4ERR_SAME : nfsstat4.NFS4_OK;
        }

        private async Task<Nfs40CompoundOperationResult> HandleVerifyAsync(
            fattr4? requestedAttributes,
            Nfs40CompoundState state,
            bool expectMatch,
            CancellationToken cancellationToken)
        {
            Func<nfsstat4, Nfs40CompoundOperationResult> createResult = expectMatch
                ? CreateVerifyResult
                : CreateNotVerifyResult;

            if (!Nfs40AttributeEncoder.TryValidateAttributePayload(
                requestedAttributes,
                includeIdentityAttributes: _server.Capabilities.IdMapper is not null,
                includeAclAttributes: _server.Capabilities.Acls is not null,
                out nfsstat4 validationStatus))
            {
                return createResult(validationStatus);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return createResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return createResult(refreshStatus);
            }

            TryCreateAttributesResult attributeResult =
                await Nfs40AttributeEncoder.TryCreateAttributesAsync(
                    _server,
                    refreshedHandle,
                    requestedAttributes!.attrmask,
                    cancellationToken).ConfigureAwait(false);
            if (attributeResult.Attributes is null)
            {
                return createResult(attributeResult.ErrorStatus);
            }

            byte[] expectedBytes = requestedAttributes.attr_vals?.Value ?? Array.Empty<byte>();
            byte[] actualBytes = attributeResult.Attributes.attr_vals?.Value ?? Array.Empty<byte>();
            return createResult(CompareVerifiedAttributes(expectedBytes, actualBytes, expectMatch));
        }

        private Nfs40CompoundOperationResult HandleDelegationPurge(nfs_argop4 operation)
        {
            if (operation.opdelegpurge is null)
            {
                return CreateDelegationPurgeResult(nfsstat4.NFS4ERR_BADXDR);
            }

            return CreateDelegationPurgeResult(nfsstat4.NFS4ERR_NOTSUPP);
        }

        private async Task<Nfs40CompoundOperationResult> HandleOpenAttributeAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            if (operation.opopenattr is null)
            {
                return CreateOpenAttributeResult(nfsstat4.NFS4ERR_BADXDR);
            }

            if (!state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle))
            {
                return CreateOpenAttributeResult(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            (Nfs40CompoundResolvedHandle? refreshedHandle, nfsstat4 refreshStatus) =
                await TryRefreshResolvedHandleAsync(currentHandle!, cancellationToken).ConfigureAwait(false);
            if (refreshedHandle is null)
            {
                return CreateOpenAttributeResult(refreshStatus);
            }

            // RFC 7530 16.17.5: without named attribute support every object gets NFS4ERR_NOTSUPP (NFS4ERR_BADTYPE is not
            // an OPENATTR error).
            return CreateOpenAttributeResult(nfsstat4.NFS4ERR_NOTSUPP);
        }

        private Nfs40CompoundOperationResult HandleReleaseLockOwner(nfs_argop4 operation)
        {
            if (operation.oprelease_lockowner?.lock_owner is null)
            {
                return CreateReleaseLockOwnerResult(nfsstat4.NFS4ERR_BADXDR);
            }

            return CreateReleaseLockOwnerResult(_stateManager.ReleaseLockOwner(
                operation.oprelease_lockowner.lock_owner.clientid,
                operation.oprelease_lockowner.lock_owner.owner ?? Array.Empty<byte>()));
        }

        private static READDIR4res CreateReadDirectorySuccessResult(
            byte[] cookieVerifier,
            IReadOnlyList<entry4> entries,
            bool eof)
        {
            return new READDIR4res
            {
                status = nfsstat4.NFS4_OK,
                resok4 = new READDIR4resok
                {
                    cookieverf = new verifier4
                    {
                        Value = cookieVerifier,
                    },
                    reply = new dirlist4
                    {
                        entries = Nfs40DirectoryListingSupport.BuildEntryList(entries),
                        eof = eof,
                    },
                },
            };
        }

        private async Task<entry4> CreateDirectoryEntryAsync(
            string exportPath,
            bitmap4? attributeRequest,
            NfsDirectoryEntryInfo directoryEntry,
            ulong cookie,
            CancellationToken cancellationToken)
        {
            NfsFileHandleTarget childTarget = new NfsFileHandleTarget(exportPath, directoryEntry.PathInfo.Path, directoryEntry.PathInfo.Identity);
            NfsFileHandle childFileHandle =
                await _server.CreateFileHandleAsync(childTarget, cancellationToken).ConfigureAwait(false);
            Nfs40CompoundResolvedHandle childHandle =
                new Nfs40CompoundResolvedHandle(childFileHandle, childTarget, directoryEntry.PathInfo);

            TryCreateAttributesResult attributeResult =
                await Nfs40AttributeEncoder.TryCreateAttributesAsync(
                    _server,
                    childHandle,
                    attributeRequest,
                    cancellationToken).ConfigureAwait(false);
            if (attributeResult.Attributes is null)
            {
                throw new Nfs40AttributeEncodingException(attributeResult.ErrorStatus);
            }

            fattr4 attributes = attributeResult.Attributes;
            return new entry4
            {
                cookie = new nfs_cookie4
                {
                    Value = cookie,
                },
                name = new component4
                {
                    Value = new utf8str_cs
                    {
                        Value = new utf8string
                        {
                            Value = Encoding.UTF8.GetBytes(directoryEntry.Name),
                        },
                    },
                },
                attrs = attributes,
            };
        }

        private async Task<Nfs40CompoundResolvedHandle> CreateResolvedHandleAsync(
            NfsFileHandleTarget target,
            CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse pathInfoResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(target.SourcePath, cancellationToken)).ConfigureAwait(false);
            NfsFileHandleTarget identifiedTarget = NfsObjectIdentitySupport.WithIdentity(target, pathInfoResponse.PathInfo);
            NfsFileHandle fileHandle = await _server.CreateFileHandleAsync(identifiedTarget, cancellationToken).ConfigureAwait(false);

            return new Nfs40CompoundResolvedHandle(fileHandle, identifiedTarget, pathInfoResponse.PathInfo);
        }

        private async Task<NfsPathInfo> GetPathInfoAsync(string sourcePath, CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse pathInfoResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(sourcePath, cancellationToken)).ConfigureAwait(false);
            return pathInfoResponse.PathInfo;
        }

        private async Task<NfsPathInfo> LookupChildPathInfoAsync(
            NfsFileHandleTarget directoryTarget,
            string entryName,
            CancellationToken cancellationToken)
        {
            NfsLookupPathResponse lookupResponse;
            try
            {
                lookupResponse =
                    await _server.Settings.InstrumentedFileSystem.LookupPathAsync(
                        new NfsLookupPathRequest(
                            directoryTarget.SourcePath,
                            entryName,
                            cancellationToken)).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException exception) when (exception is not NfsNotPermittedException)
            {
                // The directory may not be searched; the operation that asked fails on the host call it makes next.
                return new NfsPathInfo(OpenNFS.Server.Internal.NfsSourcePath.Combine(directoryTarget.SourcePath, entryName), NfsPathKind.Missing);
            }

            return lookupResponse.PathInfo;
        }

        private async Task<Nfs40CompoundResolvedHandle> RefreshResolvedHandleAsync(
            Nfs40CompoundResolvedHandle resolvedHandle,
            CancellationToken cancellationToken)
        {
            NfsGetPathInfoResponse pathInfoResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(resolvedHandle.Target.SourcePath, cancellationToken)).ConfigureAwait(false);

            if (!pathInfoResponse.PathInfo.Exists)
            {
                throw new FileNotFoundException("The resolved filehandle target no longer exists.", resolvedHandle.Target.SourcePath);
            }

            return new Nfs40CompoundResolvedHandle(
                resolvedHandle.FileHandle,
                resolvedHandle.Target,
                pathInfoResponse.PathInfo);
        }

        private async Task<Nfs40CompoundResolvedHandle> ResolveExistingFileHandleAsync(
            byte[] fileHandleBytes,
            CancellationToken cancellationToken)
        {
            NfsResolveFileHandleResponse resolutionResponse =
                await _server.ResolveFileHandleAsync(
                    new NfsResolveFileHandleRequest(new NfsFileHandle(fileHandleBytes), cancellationToken)).ConfigureAwait(false);

            if (resolutionResponse.Resolution.IsMalformed && !resolutionResponse.Resolution.Found)
            {
                // RFC 7530 4.2.3 and 16.20.4: bytes that are not in the server's handle format are NFS4ERR_BADHANDLE.
                throw new InvalidDataException("The supplied NFSv4 filehandle is not in the server's handle format.");
            }

            if (!resolutionResponse.Resolution.Found || resolutionResponse.Resolution.Target is null)
            {
                throw new FileNotFoundException("The supplied NFSv4 filehandle could not be resolved.");
            }

            NfsGetPathInfoResponse pathInfoResponse =
                await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                    new NfsGetPathInfoRequest(resolutionResponse.Resolution.Target.SourcePath, cancellationToken)).ConfigureAwait(false);

            if (!pathInfoResponse.PathInfo.Exists)
            {
                throw new FileNotFoundException(
                    "The resolved NFSv4 filehandle target no longer exists.",
                    resolutionResponse.Resolution.Target.SourcePath);
            }

            return new Nfs40CompoundResolvedHandle(
                new NfsFileHandle(fileHandleBytes),
                resolutionResponse.Resolution.Target,
                pathInfoResponse.PathInfo);
        }

        private static nfsstat4 PrecheckOperation(nfs_argop4 operation, Nfs40CompoundState state)
        {
            bool hasHandle = state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? _);
            switch (operation.argop)
            {
                case nfs_opnum4.OP_LOCK:
                    return hasHandle ? ValidateLockRange(operation.oplock?.offset, operation.oplock?.length) : nfsstat4.NFS4_OK;
                case nfs_opnum4.OP_LOCKT:
                    return hasHandle ? ValidateLockRange(operation.oplockt?.offset, operation.oplockt?.length) : nfsstat4.NFS4_OK;
                case nfs_opnum4.OP_LOCKU:
                    return hasHandle ? ValidateLockRange(operation.oplocku?.offset, operation.oplocku?.length) : nfsstat4.NFS4_OK;
                default:
                    return nfsstat4.NFS4_OK;
            }
        }

        /// <summary>
        /// RFC 7530 16.10.4: a lock length of zero, or a length other than NFS4_UINT64_MAX whose range passes 2^64 - 1, is
        /// NFS4ERR_INVAL.
        /// </summary>
        private static nfsstat4 ValidateLockRange(offset4? offset, length4? length)
        {
            if (offset is null || length is null)
            {
                return nfsstat4.NFS4_OK;
            }

            if (length.Value == 0UL || (length.Value != ulong.MaxValue && length.Value > ulong.MaxValue - offset.Value))
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            return nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// RFC 7530 16.1.4: ACCESS reports the rights the server would allow, so MODIFY, EXTEND and DELETE are not granted
        /// on an export the host exported read-only.
        /// </summary>
        private async Task<Nfs40CompoundOperationResult> RestrictAccessOnReadOnlyExportAsync(
            Nfs40CompoundOperationResult result,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            ACCESS4resok? granted = result.ResponseOperation.opaccess?.resok4;
            if (result.Status != nfsstat4.NFS4_OK
                || granted is null
                || !state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle)
                || currentHandle is null
                || !await IsReadOnlyExportAsync(currentHandle, cancellationToken).ConfigureAwait(false))
            {
                return result;
            }

            granted.access &= ~(uint)(Nfs40Constants.ACCESS4_MODIFY | Nfs40Constants.ACCESS4_EXTEND | Nfs40Constants.ACCESS4_DELETE);
            return result;
        }

        private async Task<bool> IsReadOnlyExportAsync(Nfs40CompoundResolvedHandle handle, CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> exports = await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < exports.Count; index++)
            {
                if (string.Equals(exports[index].ExportPath, handle.Target.ExportPath, StringComparison.Ordinal))
                {
                    return exports[index].ReadOnly;
                }
            }

            return false;
        }

        private async Task<bool> ModifiesReadOnlyExportAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            CancellationToken cancellationToken)
        {
            bool modifies = operation.argop switch
            {
                nfs_opnum4.OP_CREATE => true,
                nfs_opnum4.OP_LINK => true,
                nfs_opnum4.OP_REMOVE => true,
                nfs_opnum4.OP_RENAME => true,
                nfs_opnum4.OP_SETATTR => true,
                nfs_opnum4.OP_WRITE => true,
                nfs_opnum4.OP_OPEN => operation.opopen is not null
                    && ((operation.opopen.share_access & 2U) != 0U
                        || operation.opopen.openhow?.opentype == opentype4.OPEN4_CREATE),
                _ => false,
            };
            if (!modifies || !state.TryGetCurrentHandle(out Nfs40CompoundResolvedHandle? currentHandle) || currentHandle is null)
            {
                return false;
            }

            return await IsReadOnlyExportAsync(currentHandle, cancellationToken).ConfigureAwait(false);
        }

        private static OpenNfsExportDefinition SelectRootExport(IReadOnlyList<OpenNfsExportDefinition> exports)
        {
            OpenNfsExportDefinition selected = exports[0];
            for (int index = 0; index < exports.Count; index++)
            {
                OpenNfsExportDefinition candidate = exports[index];
                if (string.Equals(candidate.ExportPath, "/", StringComparison.Ordinal))
                {
                    return candidate;
                }

                if (string.CompareOrdinal(candidate.ExportPath, selected.ExportPath) < 0)
                {
                    selected = candidate;
                }
            }

            return selected;
        }

        private async Task<(Nfs40CompoundResolvedHandle? Handle, nfsstat4 Status)> TryRefreshResolvedHandleAsync(
            Nfs40CompoundResolvedHandle resolvedHandle,
            CancellationToken cancellationToken)
        {
            try
            {
                return (await RefreshResolvedHandleAsync(resolvedHandle, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK);
            }
            catch (FileNotFoundException)
            {
                return (null, nfsstat4.NFS4ERR_STALE);
            }
        }

        private async Task<(Nfs40CompoundResolvedHandle? Handle, nfsstat4 Status)> TryResolveParentHandleAsync(
            Nfs40CompoundResolvedHandle currentHandle,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> exports =
                await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsExportDefinition? owningExport = null;

            for (int index = 0; index < exports.Count; index++)
            {
                if (string.Equals(exports[index].ExportPath, currentHandle.Target.ExportPath, StringComparison.Ordinal))
                {
                    owningExport = exports[index];
                    break;
                }
            }

            if (owningExport is null)
            {
                return (null, nfsstat4.NFS4ERR_STALE);
            }

            if (_server.Settings.InstrumentedObjectIdentity is not null)
            {
                return await TryResolveOpaqueParentHandleAsync(currentHandle, owningExport, cancellationToken).ConfigureAwait(false);
            }

            if (!Nfs40MutationSupport.IsSamePath(currentHandle.Target.SourcePath, owningExport.SourcePath)
                && !Nfs40MutationSupport.IsDescendantPath(currentHandle.Target.SourcePath, owningExport.SourcePath))
            {
                return (null, nfsstat4.NFS4ERR_STALE);
            }

            if (Nfs40MutationSupport.IsSamePath(currentHandle.Target.SourcePath, owningExport.SourcePath))
            {
                return (null, nfsstat4.NFS4ERR_NOENT);
            }

            string? parentSourcePath = OpenNFS.Server.Internal.NfsSourcePath.GetDirectoryName(currentHandle.Target.SourcePath);
            if (string.IsNullOrWhiteSpace(parentSourcePath))
            {
                return (null, nfsstat4.NFS4ERR_NOENT);
            }

            if (!Nfs40MutationSupport.IsSamePath(parentSourcePath, owningExport.SourcePath)
                && !Nfs40MutationSupport.IsDescendantPath(parentSourcePath, owningExport.SourcePath))
            {
                return (null, nfsstat4.NFS4ERR_NOENT);
            }

            Nfs40CompoundResolvedHandle parentHandle =
                await CreateResolvedHandleAsync(
                    new NfsFileHandleTarget(currentHandle.Target.ExportPath, parentSourcePath),
                    cancellationToken).ConfigureAwait(false);
            return (parentHandle, nfsstat4.NFS4_OK);
        }

        private async Task<(Nfs40CompoundResolvedHandle? Handle, nfsstat4 Status)> TryResolveOpaqueParentHandleAsync(
            Nfs40CompoundResolvedHandle currentHandle,
            OpenNfsExportDefinition owningExport,
            CancellationToken cancellationToken)
        {
            NfsCheckExportMembershipResponse membership =
                await _server.Settings.InstrumentedObjectIdentity!.CheckExportMembershipAsync(
                    new NfsCheckExportMembershipRequest(
                        owningExport.ExportPath,
                        owningExport.SourcePath,
                        currentHandle.Target.SourcePath,
                        cancellationToken)).ConfigureAwait(false);
            if (!membership.IsMember)
            {
                return (null, nfsstat4.NFS4ERR_STALE);
            }

            if (NfsObjectIdentitySupport.IsSameObject(currentHandle.Target.SourcePath, owningExport.SourcePath))
            {
                return (null, nfsstat4.NFS4ERR_NOENT);
            }

            NfsGetParentResponse parentResponse =
                await _server.Settings.InstrumentedObjectIdentity.GetParentAsync(
                    new NfsGetParentRequest(
                        owningExport.ExportPath,
                        owningExport.SourcePath,
                        currentHandle.Target.SourcePath,
                        cancellationToken)).ConfigureAwait(false);
            if (parentResponse.Parent is null || !parentResponse.Parent.Exists)
            {
                return (null, nfsstat4.NFS4ERR_NOENT);
            }

            NfsFileHandleTarget parentTarget = new NfsFileHandleTarget(
                currentHandle.Target.ExportPath,
                parentResponse.Parent.Path,
                parentResponse.Parent.Identity);
            NfsFileHandle parentFileHandle = await _server.CreateFileHandleAsync(parentTarget, cancellationToken).ConfigureAwait(false);
            return (new Nfs40CompoundResolvedHandle(parentFileHandle, parentTarget, parentResponse.Parent), nfsstat4.NFS4_OK);
        }
    }
}
