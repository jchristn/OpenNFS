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
                        _Settings.LockConflictScope,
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
                        ? new NfsLockResponse(NfsLockDisposition.Blocked)
                        : new NfsLockResponse(NfsLockDisposition.Denied, ToConflict(result.Conflict!));
                }

                case NfsLockOperation.Test:
                {
                    NfsStateLockResult result = await store.TestLockAsync(
                        record,
                        _Settings.LockConflictScope,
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
