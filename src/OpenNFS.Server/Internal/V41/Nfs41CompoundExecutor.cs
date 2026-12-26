namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.HostStatus;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Evaluates NFSv4.1 COMPOUND requests (RFC 8881 Sections 2.10.6 and 16.2): SEQUENCE placement and the
    /// session reply cache, sessionless operations, per-operation dispatch, and the reply size limits of the
    /// session's fore channel. The result is the encoded COMPOUND4res, so a replay returns the cached bytes.
    /// With a minor version extension it also evaluates minor version 2 COMPOUNDs: RFC 7862 Sections 1.2 and 13 define
    /// NFSv4.2 as NFSv4.1 plus OPTIONAL operations, so the same sessions, state and operations serve both, and only the
    /// operations NFSv4.2 adds go to the extension.
    /// </summary>
    internal sealed class Nfs41CompoundExecutor
    {
        internal const uint SupportedMinorVersion = 1U;

        /// <summary>Bytes of an accepted RPC reply header ahead of the COMPOUND4res (xid through accept_stat, AUTH_NONE verifier).</summary>
        internal const uint RpcReplyHeaderSize = 24U;

        private const uint MaximumDecodedOperations = 1024U;

        private readonly Nfs41OperationServices _Services;
        private readonly Nfs41FileHandleOperations _FileHandles;
        private readonly Nfs41AttributeOperations _Attributes;
        private readonly Nfs41NamespaceOperations _Namespace;
        private readonly Nfs41DirectoryOperations _Directories;
        private readonly Nfs41IoOperations _Io;
        private readonly Nfs41OpenOperations _Opens;
        private readonly Nfs41DelegationOperations _DelegationOperations;
        private readonly Nfs41LockOperations _Locks;
        private readonly Nfs41SessionOperations _Sessions;
        private readonly INfs41MinorVersionExtension? _Extension;
        private readonly bool _ServesMinorVersion1;

        internal Nfs41CompoundExecutor(Nfs41OperationServices services)
            : this(services, null, true)
        {
        }

        /// <summary>
        /// Creates an executor over shared services. Minor version 1 is served when <paramref name="servesMinorVersion1"/> is
        /// true; the extension's minor version is served when an extension is given. Any other minor version is answered with
        /// NFS4ERR_MINOR_VERS_MISMATCH (RFC 8881 16.2.3).
        /// </summary>
        internal Nfs41CompoundExecutor(Nfs41OperationServices services, INfs41MinorVersionExtension? extension, bool servesMinorVersion1)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
            _Extension = extension;
            _ServesMinorVersion1 = servesMinorVersion1;
            _FileHandles = new Nfs41FileHandleOperations(services);
            _Attributes = new Nfs41AttributeOperations(services);
            _Namespace = new Nfs41NamespaceOperations(services);
            _Directories = new Nfs41DirectoryOperations(services);
            _Io = new Nfs41IoOperations(services);
            _Opens = new Nfs41OpenOperations(services);
            _DelegationOperations = services.DelegationOperations;
            _Locks = new Nfs41LockOperations(services);
            _Sessions = new Nfs41SessionOperations(services);
        }

        internal Nfs41OperationServices Services => _Services;

        internal Nfs41LockOperations Locks => _Locks;

        /// <summary>
        /// Executes a COMPOUND payload. Returns null when the COMPOUND header itself cannot be decoded, which the
        /// caller answers with GARBAGE_ARGS.
        /// </summary>
        internal async Task<byte[]?> ExecuteAsync(ReadOnlyMemory<byte> payload, Nfs41RequestContext request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            Nfs41DecodedCompound? compound = Nfs41CompoundDecoder.Decode(payload, MaximumDecodedOperations, _Extension);
            if (compound is null)
            {
                return null;
            }

            Nfs41ReplyBuilder reply = new Nfs41ReplyBuilder(compound.Tag);
            if (!ServesMinorVersion(compound.MinorVersion))
            {
                // RFC 8881 16.2.3: an unsupported minor version gets NFS4ERR_MINOR_VERS_MISMATCH and no results.
                return reply.Build(nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH);
            }

            IReadOnlyList<Nfs41DecodedOperation> operations = compound.Operations;
            if (operations.Count == 0)
            {
                return reply.Build(nfsstat4.NFS4_OK);
            }

            Nfs41CompoundEnvironment environment = new Nfs41CompoundEnvironment(
                request,
                compound.MinorVersion,
                _Services.GetAttributeOptions(compound.MinorVersion),
                cancellationToken);
            Nfs41DecodedOperation first = operations[0];
            if (first.DecodeStatus != nfsstat4.NFS4_OK)
            {
                reply.AddEncoded(CreateDecodeFailure(first).Encoded);
                return reply.Build(first.DecodeStatus);
            }

            if (first.Operation == nfs_opnum4.OP_SEQUENCE)
            {
                return await ExecuteSessionCompoundAsync(compound, environment, reply).ConfigureAwait(false);
            }

            if (IsSessionlessOperation(first.Operation))
            {
                if (compound.DeclaredOperationCount > 1U)
                {
                    // RFC 8881 18.35.3, 18.36.3, 18.34.3, 18.37.3, 18.50.3: without SEQUENCE these MUST be the only operation.
                    reply.Add(Nfs41ResultFactory.CreateStatus(first.Operation, nfsstat4.NFS4ERR_NOT_ONLY_OP));
                    return reply.Build(nfsstat4.NFS4ERR_NOT_ONLY_OP);
                }

                environment.IsLastOperation = true;
                Nfs41OperationOutcome single = await ExecuteInstrumentedAsync(first, environment).ConfigureAwait(false);
                reply.AddEncoded(single.Encoded);
                return reply.Build(single.Status);
            }

            // RFC 8881 2.10.6 and 15.2: any other first operation must be preceded by SEQUENCE; operations a
            // minor version 1 server MUST NOT implement are answered with NFS4ERR_NOTSUPP instead.
            nfsstat4 status = IsMustNotImplementOperation(first.Operation) ? nfsstat4.NFS4ERR_NOTSUPP : nfsstat4.NFS4ERR_OP_NOT_IN_SESSION;
            reply.AddEncoded(Nfs41OperationOutcome.ForStatus((uint)first.Operation, status).Encoded);
            return reply.Build(status);
        }

        private bool ServesMinorVersion(uint minorVersion)
        {
            if (minorVersion == SupportedMinorVersion)
            {
                return _ServesMinorVersion1;
            }

            return _Extension is not null && minorVersion == _Extension.MinorVersion;
        }

        internal static bool IsSessionlessOperation(nfs_opnum4 operation)
        {
            return operation == nfs_opnum4.OP_EXCHANGE_ID
                || operation == nfs_opnum4.OP_CREATE_SESSION
                || operation == nfs_opnum4.OP_DESTROY_SESSION
                || operation == nfs_opnum4.OP_DESTROY_CLIENTID
                || operation == nfs_opnum4.OP_BIND_CONN_TO_SESSION;
        }

        internal static bool IsMustNotImplementOperation(nfs_opnum4 operation)
        {
            // RFC 8881 Section 17, operations marked MNI for minor version 1.
            return operation == nfs_opnum4.OP_OPEN_CONFIRM
                || operation == nfs_opnum4.OP_RELEASE_LOCKOWNER
                || operation == nfs_opnum4.OP_RENEW
                || operation == nfs_opnum4.OP_SETCLIENTID
                || operation == nfs_opnum4.OP_SETCLIENTID_CONFIRM;
        }

        private static Nfs41OperationOutcome CreateDecodeFailure(Nfs41DecodedOperation operation)
        {
            if (operation.DecodeStatus == nfsstat4.NFS4ERR_OP_ILLEGAL)
            {
                return Nfs41OperationOutcome.From(Nfs41ResultFactory.CreateIllegal());
            }

            return Nfs41OperationOutcome.ForStatus((uint)operation.Operation, operation.DecodeStatus);
        }

        private static string DescribeSequence(Nfs41SequenceDecision decision)
        {
            switch (decision.Disposition)
            {
                case Nfs41SequenceDisposition.New:
                    return OpenNfsTelemetryNames.SlotStateFresh;
                case Nfs41SequenceDisposition.ReplayCached:
                    return OpenNfsTelemetryNames.SlotStateReplay;
                case Nfs41SequenceDisposition.ReplayUncached:
                    return OpenNfsTelemetryNames.SlotStateRetryUncached;
                default:
                    nfsstat4? status = decision.Result.sr_status;
                    if (status == nfsstat4.NFS4ERR_BADSLOT)
                    {
                        return OpenNfsTelemetryNames.SlotStateBadSlot;
                    }

                    if (status == nfsstat4.NFS4ERR_SEQ_MISORDERED)
                    {
                        return OpenNfsTelemetryNames.SlotStateMisordered;
                    }

                    return OpenNfsTelemetryNames.ValueOther;
            }
        }

        private async Task<byte[]> ExecuteSessionCompoundAsync(Nfs41DecodedCompound compound, Nfs41CompoundEnvironment environment, Nfs41ReplyBuilder reply)
        {
            IReadOnlyList<Nfs41DecodedOperation> operations = compound.Operations;
            SEQUENCE4args arguments = operations[0].Arguments?.opsequence ?? new SEQUENCE4args();
            long startTimestamp = Stopwatch.GetTimestamp();
            string minorVersionName = environment.MinorVersionName;
            Activity? activity = OpenNfsServerInstrumentation.StartCompoundOperation(minorVersionName, (int)nfs_opnum4.OP_SEQUENCE);
            Nfs41SequenceDecision decision = _Services.State.BeginSequence(
                arguments,
                environment.Request.ConnectionId,
                environment.Request.Principal,
                (int)Math.Min(compound.DeclaredOperationCount, (uint)int.MaxValue),
                environment.Request.RequestSize);
            OpenNfsServerInstrumentation.RecordSequenceResult(DescribeSequence(decision));
            nfsstat4 sequenceStatus = decision.Result.sr_status ?? nfsstat4.NFS4ERR_SERVERFAULT;
            OpenNfsServerInstrumentation.EndCompoundOperation(activity, startTimestamp, minorVersionName, (int)nfs_opnum4.OP_SEQUENCE, (int)sequenceStatus);

            nfs_resop4 sequenceResult = new nfs_resop4 { resop = nfs_opnum4.OP_SEQUENCE, opsequence = decision.Result };
            switch (decision.Disposition)
            {
                case Nfs41SequenceDisposition.Error:
                    // RFC 8881 18.46.3: a failed SEQUENCE leaves the slot untouched and ends the COMPOUND.
                    reply.Add(sequenceResult);
                    return reply.Build(sequenceStatus);
                case Nfs41SequenceDisposition.ReplayCached:
                    return decision.CachedReply!;
                case Nfs41SequenceDisposition.ReplayUncached:
                    reply.Add(sequenceResult);
                    if (operations.Count > 1)
                    {
                        // RFC 8881 2.10.6.1.3: a retry of an uncached request gets NFS4ERR_RETRY_UNCACHED_REP on
                        // the operation after SEQUENCE.
                        reply.AddEncoded(Nfs41OperationOutcome.ForStatus(SafeOperation(operations[1]), nfsstat4.NFS4ERR_RETRY_UNCACHED_REP).Encoded);
                        return reply.Build(nfsstat4.NFS4ERR_RETRY_UNCACHED_REP);
                    }

                    return reply.Build(nfsstat4.NFS4_OK);
            }

            Nfs41SessionRecord session = decision.Session!;
            environment.Session = session;
            NfsCallerContext? caller = NfsCallerContextScope.Current;
            if (caller is not null)
            {
                // Host calls made by the operations after SEQUENCE carry the session and client ID.
                NfsCallerContextScope.Replace(caller.WithSession(session.SessionId, session.Client.ClientId));
            }

            byte[]? cached = null;
            try
            {
                uint maximumResponse = session.ForeChannel.MaximumResponseSize;
                uint maximumCached = session.ForeChannel.MaximumCachedResponseSize;
                bool cacheThis = decision.CacheThis;
                byte[] encodedSequence = Nfs41ReplyBuilder.Encode(sequenceResult);
                if (cacheThis && RpcReplyHeaderSize + reply.Size + (uint)encodedSequence.Length > maximumCached)
                {
                    // RFC 8881 2.10.6.4 and 18.46.3: when even the SEQUENCE reply exceeds ca_maxresponsesize_cached,
                    // SEQUENCE itself returns NFS4ERR_REP_TOO_BIG_TO_CACHE.
                    reply.Add(new nfs_resop4
                    {
                        resop = nfs_opnum4.OP_SEQUENCE,
                        opsequence = new SEQUENCE4res { sr_status = nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE },
                    });
                    return reply.Build(nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE);
                }

                reply.AddEncoded(encodedSequence);
                nfsstat4 finalStatus = nfsstat4.NFS4_OK;
                for (int index = 1; index < operations.Count; index++)
                {
                    environment.CancellationToken.ThrowIfCancellationRequested();
                    Nfs41DecodedOperation operation = operations[index];
                    environment.IsLastOperation = index == operations.Count - 1 && compound.DeclaredOperationCount == (uint)operations.Count;
                    Nfs41OperationOutcome result;
                    if (operation.DecodeStatus != nfsstat4.NFS4_OK)
                    {
                        result = CreateDecodeFailure(operation);
                    }
                    else
                    {
                        result = await ExecuteInstrumentedAsync(operation, environment).ConfigureAwait(false);
                    }

                    nfsstat4 status = result.Status;
                    byte[] encoded = result.Encoded;
                    uint projected = RpcReplyHeaderSize + reply.Size + (uint)encoded.Length;
                    if (projected > maximumResponse)
                    {
                        // RFC 8881 2.10.6.4: a reply that would exceed ca_maxresponsesize is NFS4ERR_REP_TOO_BIG.
                        status = nfsstat4.NFS4ERR_REP_TOO_BIG;
                        encoded = Nfs41OperationOutcome.ForStatus(SafeOperation(operation), status).Encoded;
                    }
                    else if (cacheThis && projected > maximumCached)
                    {
                        // RFC 8881 2.10.6.4: a reply to be cached that exceeds ca_maxresponsesize_cached.
                        status = nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE;
                        encoded = Nfs41OperationOutcome.ForStatus(SafeOperation(operation), status).Encoded;
                    }

                    reply.AddEncoded(encoded);
                    if (status != nfsstat4.NFS4_OK)
                    {
                        finalStatus = status;
                        break;
                    }
                }

                byte[] bytes = reply.Build(finalStatus);
                if (cacheThis)
                {
                    // Every operation was checked against ca_maxresponsesize_cached above; an
                    // NFS4ERR_REP_TOO_BIG_TO_CACHE reply is itself cached (RFC 8881 2.10.6.4).
                    cached = bytes;
                }

                return bytes;
            }
            finally
            {
                _Services.State.CompleteSequence(session, decision.SlotId, cached);
            }
        }

        private static uint SafeOperation(Nfs41DecodedOperation operation)
        {
            return operation.DecodeStatus == nfsstat4.NFS4ERR_OP_ILLEGAL ? (uint)nfs_opnum4.OP_ILLEGAL : (uint)operation.Operation;
        }

        private async Task<Nfs41OperationOutcome> ExecuteInstrumentedAsync(Nfs41DecodedOperation operation, Nfs41CompoundEnvironment environment)
        {
            int operationNumber = (int)operation.Operation;
            string minorVersionName = environment.MinorVersionName;
            long startTimestamp = Stopwatch.GetTimestamp();
            Activity? activity = OpenNfsServerInstrumentation.StartCompoundOperation(minorVersionName, operationNumber);
            using HostStatusScope hostStatus = HostStatusScope.Enter();
            try
            {
                Nfs41OperationOutcome result;
                if (operation.ExtensionArguments is not null && _Extension is not null)
                {
                    result = await _Extension.ExecuteAsync((uint)operation.Operation, operation.ExtensionArguments, environment).ConfigureAwait(false);
                }
                else
                {
                    result = Nfs41OperationOutcome.From(await DispatchAsync(operation, environment).ConfigureAwait(false));
                }

                nfsstat4 resolved = hostStatus.Resolve(
                    result.Status,
                    nfsstat4.NFS4_OK,
                    nfsstat4.NFS4ERR_DELAY,
                    nfsstat4.NFS4ERR_PERM,
                    new[] { nfsstat4.NFS4ERR_ACCESS });
                if (resolved != result.Status)
                {
                    // The host said why the operation failed, and the handler mapped the exception to something else.
                    result = Nfs41OperationOutcome.ForStatus((uint)operation.Operation, resolved);
                }

                OpenNfsServerInstrumentation.EndCompoundOperation(activity, startTimestamp, minorVersionName, operationNumber, (int)result.Status);
                return result;
            }
            catch (OperationCanceledException exception)
            {
                OpenNfsServerInstrumentation.FailCompoundOperation(activity, startTimestamp, minorVersionName, operationNumber, exception);
                throw;
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                // A host failure that escaped an operation's own mapping still answers the operation.
                OpenNfsServerInstrumentation.FailCompoundOperation(activity, startTimestamp, minorVersionName, operationNumber, exception);
                return Nfs41OperationOutcome.ForStatus((uint)operation.Operation, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }
        }

        private async Task<nfs_resop4> DispatchAsync(Nfs41DecodedOperation decoded, Nfs41CompoundEnvironment environment)
        {
            nfs_argop4 arguments = decoded.Arguments!;
            nfs_opnum4 operation = decoded.Operation;
            if (IsMustNotImplementOperation(operation))
            {
                return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_NOTSUPP);
            }

            // RFC 8881 10.4.4: an operation that conflicts with another client's delegation waits for its recall.
            nfs_resop4? delayed = await _DelegationOperations.CheckConflictsAsync(operation, arguments, environment).ConfigureAwait(false);
            if (delayed is not null)
            {
                return delayed;
            }

            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS:
                    return await _Attributes.AccessAsync(arguments.opaccess, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_CLOSE:
                    return _Opens.Close(arguments.opclose, environment);
                case nfs_opnum4.OP_COMMIT:
                    return await _Io.CommitAsync(arguments.opcommit, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_CREATE:
                    return await _Namespace.CreateAsync(arguments.opcreate, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_DELEGRETURN:
                    return await _DelegationOperations.DelegationReturnAsync(arguments.opdelegreturn, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_GETATTR:
                    return await _Attributes.GetAttributesAsync(arguments.opgetattr, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_GETFH:
                    return _FileHandles.GetFileHandle(environment);
                case nfs_opnum4.OP_LINK:
                    return await _Namespace.LinkAsync(arguments.oplink, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_LOCK:
                    return await _Locks.LockAsync(arguments.oplock, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_LOCKT:
                    return await _Locks.TestLockAsync(arguments.oplockt, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_LOCKU:
                    return await _Locks.UnlockAsync(arguments.oplocku, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_LOOKUP:
                    return await _FileHandles.LookupAsync(arguments.oplookup, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_LOOKUPP:
                    return await _FileHandles.LookupParentAsync(environment).ConfigureAwait(false);
                case nfs_opnum4.OP_NVERIFY:
                    return await _Attributes.VerifyAsync(operation, arguments.opnverify?.obj_attributes, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_OPEN:
                    return await _Opens.OpenAsync(arguments.opopen, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    return _Opens.Downgrade(arguments.opopen_downgrade, environment);
                case nfs_opnum4.OP_PUTFH:
                    return await _FileHandles.PutFileHandleAsync(arguments.opputfh, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_PUTPUBFH:
                case nfs_opnum4.OP_PUTROOTFH:
                    return await _FileHandles.PutRootFileHandleAsync(operation, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_READ:
                    return await _Io.ReadAsync(arguments.opread, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_READDIR:
                    return await _Directories.ReadDirectoryAsync(arguments.opreaddir, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_READLINK:
                    return await _Namespace.ReadLinkAsync(environment).ConfigureAwait(false);
                case nfs_opnum4.OP_REMOVE:
                    return await _Namespace.RemoveAsync(arguments.opremove, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_RENAME:
                    return await _Namespace.RenameAsync(arguments.oprename, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_RESTOREFH:
                    return _FileHandles.RestoreFileHandle(environment);
                case nfs_opnum4.OP_SAVEFH:
                    return _FileHandles.SaveFileHandle(environment);
                case nfs_opnum4.OP_SECINFO:
                    return await _FileHandles.SecurityInfoAsync(arguments.opsecinfo, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_SETATTR:
                    return await _Attributes.SetAttributesAsync(arguments.opsetattr, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_VERIFY:
                    return await _Attributes.VerifyAsync(operation, arguments.opverify?.obj_attributes, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_WRITE:
                    return await _Io.WriteAsync(arguments.opwrite, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_WANT_DELEGATION:
                    return await _DelegationOperations.WantDelegationAsync(arguments.opwant_delegation, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_SECINFO_NO_NAME:
                    return await _FileHandles.SecurityInfoNoNameAsync(arguments.opsecinfo_no_name, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_EXCHANGE_ID:
                case nfs_opnum4.OP_CREATE_SESSION:
                case nfs_opnum4.OP_DESTROY_SESSION:
                case nfs_opnum4.OP_DESTROY_CLIENTID:
                case nfs_opnum4.OP_BIND_CONN_TO_SESSION:
                case nfs_opnum4.OP_BACKCHANNEL_CTL:
                case nfs_opnum4.OP_SEQUENCE:
                case nfs_opnum4.OP_SET_SSV:
                case nfs_opnum4.OP_TEST_STATEID:
                case nfs_opnum4.OP_FREE_STATEID:
                    return _Sessions.Execute(operation, arguments, environment);
                case nfs_opnum4.OP_RECLAIM_COMPLETE:
                    return await _Sessions.ReclaimCompleteAsync(arguments.opreclaim_complete, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_DELEGPURGE:
                case nfs_opnum4.OP_OPENATTR:
                case nfs_opnum4.OP_GET_DIR_DELEGATION:
                case nfs_opnum4.OP_GETDEVICEINFO:
                case nfs_opnum4.OP_GETDEVICELIST:
                case nfs_opnum4.OP_LAYOUTCOMMIT:
                case nfs_opnum4.OP_LAYOUTGET:
                case nfs_opnum4.OP_LAYOUTRETURN:
                    // RFC 8881 Section 17: OPTIONAL operations this server does not implement.
                    return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_NOTSUPP);
                default:
                    return Nfs41ResultFactory.CreateIllegal();
            }
        }
    }
}
