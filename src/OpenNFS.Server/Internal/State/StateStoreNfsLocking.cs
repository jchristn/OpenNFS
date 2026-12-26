namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    internal sealed class StateStoreNfsLocking : INfsLocking
    {
        private readonly INfsLocking _Host;
        private readonly bool _StoreDecides;
        private readonly NfsStateSettings _Settings;
        private readonly bool _OpaqueIdentity;
        private readonly Func<DateTimeOffset> _UtcNow;
        private readonly NfsRemovedFileCoordinator? _RemovedFiles;

        internal StateStoreNfsLocking(INfsLocking host, NfsStateSettings settings, bool opaqueIdentity, NfsRemovedFileCoordinator? removedFiles)
            : this(host, settings, opaqueIdentity)
        {
            _RemovedFiles = removedFiles;
        }

        internal StateStoreNfsLocking(INfsLocking host, NfsStateSettings settings, bool opaqueIdentity, Func<DateTimeOffset>? utcNow = null)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(settings);
            _Host = host;
            _StoreDecides = ReferenceEquals(host, GrantAllNfsLocking.Instance);
            _Settings = settings;
            _OpaqueIdentity = opaqueIdentity;
            _UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        internal static string CreateClientKey(string instanceId, string callerName)
        {
            return instanceId + "|" + callerName;
        }

        public async Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            if (request.Operation == NfsLockOperation.Lock && request.Reclaim && !await MayReclaimAsync(request).ConfigureAwait(false))
            {
                return new NfsLockResponse(NfsLockDisposition.DeniedGracePeriod);
            }

            NfsLockResponse hostResponse = await _Host.ProcessLockAsync(request).ConfigureAwait(false);
            if (hostResponse.Disposition != NfsLockDisposition.Granted)
            {
                return hostResponse;
            }

            INfsStateStore store = _Settings.ResolvedStore;
            NfsStateLock record = CreateRecord(request);
            switch (request.Operation)
            {
                case NfsLockOperation.Lock:
                {
                    NfsStateLockResult result = await store.TryAcquireLockAsync(
                        record,
                        ConflictScope,
                        _UtcNow(),
                        request.CancellationToken).ConfigureAwait(false);
                    if (result.Granted)
                    {
                        return hostResponse;
                    }

                    NfsLockRequest rollback = new NfsLockRequest(
                        NfsLockOperation.Unlock,
                        request.Target,
                        request.Owner,
                        request.Range,
                        request.Exclusive,
                        block: false,
                        reclaim: false,
                        request.State,
                        request.CancellationToken);
                    _ = await _Host.ProcessLockAsync(rollback).ConfigureAwait(false);
                    if (result.LimitExceeded)
                    {
                        return new NfsLockResponse(NfsLockDisposition.DeniedNoLocks);
                    }

                    return request.Block
                        ? new NfsLockResponse(NfsLockDisposition.Blocked, ToConflict(result.Conflict!))
                        : new NfsLockResponse(NfsLockDisposition.Denied, ToConflict(result.Conflict!));
                }

                case NfsLockOperation.Test:
                {
                    NfsStateLockResult result = await store.TestLockAsync(
                        record,
                        ConflictScope,
                        _UtcNow(),
                        request.CancellationToken).ConfigureAwait(false);
                    if (result.Granted || result.Conflict is null)
                    {
                        return hostResponse;
                    }

                    return new NfsLockResponse(NfsLockDisposition.Denied, ToConflict(result.Conflict));
                }

                case NfsLockOperation.Unlock:
                    await store.ReleaseLockAsync(record, request.CancellationToken).ConfigureAwait(false);
                    if (_RemovedFiles is not null)
                    {
                        // A removed file kept for an NLM lock holder is released with its last lock.
                        await _RemovedFiles.ReleaseUnreferencedAsync(request.CancellationToken).ConfigureAwait(false);
                    }

                    return hostResponse;

                default:
                    return hostResponse;
            }
        }

        private NfsStateConflictScope ConflictScope => _StoreDecides ? NfsStateConflictScope.AllInstances : _Settings.LockConflictScope;

        private async Task<bool> MayReclaimAsync(NfsLockRequest request)
        {
            if (_Settings.NlmReclaimPolicy == NfsNlmReclaimPolicy.Accept || NfsCallerContextScope.Current?.ProtocolVersion == 4)
            {
                // The NFSv4.0 state manager checked a reclaim of its own client already.
                return true;
            }

            INfsStateStore store = _Settings.ResolvedStore;
            DateTimeOffset now = _UtcNow();
            NfsGracePeriod? grace = await store.GetGracePeriodAsync(request.CancellationToken).ConfigureAwait(false);
            if (grace is null || !grace.IsActive(now))
            {
                return false;
            }

            // An exclusive lock conflicts with what a write would, a shared one with what a read would.
            return _Settings.NlmReclaimPolicy != NfsNlmReclaimPolicy.RequireNoOtherHolder
                || !await store.HasReclaimableConflictAsync(
                    NfsStateFileKeys.Create(request.Target, _OpaqueIdentity),
                    NfsStateClientIdentities.CreateNlm(request.Owner.CallerName),
                    request.Exclusive ? NfsStateIoKind.Write : NfsStateIoKind.Read,
                    request.Range.Offset,
                    request.Range.Length == ulong.MaxValue ? 0UL : request.Range.Length,
                    now,
                    request.CancellationToken).ConfigureAwait(false);
        }

        private NfsStateLock CreateRecord(NfsLockRequest request)
        {
            return new NfsStateLock(
                NfsStateFileKeys.Create(request.Target, _OpaqueIdentity),
                CreateClientKey(_Settings.InstanceId, request.Owner.CallerName),
                _Settings.InstanceId,
                request.Owner,
                request.Range,
                request.Exclusive);
        }

        private static NfsLockConflict ToConflict(NfsStateLock conflict)
        {
            return new NfsLockConflict(conflict.Owner, conflict.Range, conflict.Exclusive);
        }
    }
}
