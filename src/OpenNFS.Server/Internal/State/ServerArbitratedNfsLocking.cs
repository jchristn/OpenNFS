namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    /// <summary>
    /// Byte-range locks kept by the server for a host that does not implement <see cref="INfsLocking"/>, with POSIX
    /// semantics: a lock conflicts with an overlapping lock of another owner when either is exclusive, a new lock replaces
    /// the owner's own locks in its range, and an unlock splits them. NFSv4.0 uses it because LOCK, LOCKT and LOCKU are
    /// REQUIRED (RFC 7530 16.10 to 16.12) and NFS4ERR_NOTSUPP is not among their errors.
    /// </summary>
    internal sealed class ServerArbitratedNfsLocking : INfsLocking, INfsFileStateParticipant
    {
        private const char KeySeparator = '\u0000';

        private readonly object _Sync = new object();
        private readonly Dictionary<string, List<ServerArbitratedHeldLock>> _LocksByFile = new Dictionary<string, List<ServerArbitratedHeldLock>>(StringComparer.Ordinal);

        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            string fileKey = request.Target.ExportPath + KeySeparator + request.Target.SourcePath;
            string ownerKey = request.Owner.CallerName + "\u0000" + Convert.ToHexString(request.Owner.ToArray()) + "\u0000" + request.Owner.ProcessId;
            ulong start = request.Range.Offset;
            ulong end = End(request.Range);
            lock (_Sync)
            {
                if (!_LocksByFile.TryGetValue(fileKey, out List<ServerArbitratedHeldLock>? locks))
                {
                    locks = new List<ServerArbitratedHeldLock>();
                    _LocksByFile[fileKey] = locks;
                }

                switch (request.Operation)
                {
                    case NfsLockOperation.Test:
                    case NfsLockOperation.Lock:
                        for (int index = 0; index < locks.Count; index++)
                        {
                            ServerArbitratedHeldLock held = locks[index];
                            if (held.OwnerKey != ownerKey && held.Start < end && start < held.End && (held.Exclusive || request.Exclusive))
                            {
                                ulong length = held.End == ulong.MaxValue ? ulong.MaxValue : held.End - held.Start;
                                return Task.FromResult(new NfsLockResponse(NfsLockDisposition.Denied, new NfsLockConflict(held.Owner, new NfsLockRange(held.Start, length), held.Exclusive)));
                            }
                        }

                        if (request.Operation == NfsLockOperation.Lock)
                        {
                            Remove(locks, ownerKey, start, end);
                            AddMerged(locks, new ServerArbitratedHeldLock(ownerKey, request.Owner, start, end, request.Exclusive));
                        }

                        break;
                    case NfsLockOperation.Unlock:
                        Remove(locks, ownerKey, start, end);
                        break;
                }

                if (locks.Count == 0)
                {
                    _LocksByFile.Remove(fileKey);
                }
            }

            return Task.FromResult(new NfsLockResponse(NfsLockDisposition.Granted));
        }

        /// <summary>
        /// Returns true when a byte-range lock is held on the file at <paramref name="sourcePath"/> in any export, so the
        /// removed-file coordinator keeps a locked file that a client removes.
        /// </summary>
        /// <param name="sourcePath">The source path.</param>
        /// <returns>True when a lock is held on it.</returns>
        public bool HoldsStateForSourcePath(string sourcePath)
        {
            lock (_Sync)
            {
                foreach (string fileKey in _LocksByFile.Keys)
                {
                    if (NfsStateSourcePaths.KeyNames(fileKey, KeySeparator, sourcePath))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Moves the locks of a source path, and of every path below it, to another source path when the object is
        /// renamed or kept at a retained path, so a later LOCKU through the object's handle releases them and a new file
        /// created at the old name does not inherit them (RFC 7530 9.1.4.4, 16.12).
        /// </summary>
        /// <param name="fromSourcePath">The source path the locks are held under.</param>
        /// <param name="toSourcePath">The source path to hold them under.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A completed task.</returns>
        public Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_Sync)
            {
                List<string> keys = new List<string>(_LocksByFile.Keys);
                for (int index = 0; index < keys.Count; index++)
                {
                    string? moved = NfsStateSourcePaths.RebaseKey(keys[index], KeySeparator, fromSourcePath, toSourcePath, normalizeResult: false);
                    if (moved is null || string.Equals(moved, keys[index], StringComparison.Ordinal))
                    {
                        continue;
                    }

                    List<ServerArbitratedHeldLock> locks = _LocksByFile[keys[index]];
                    _LocksByFile.Remove(keys[index]);
                    if (_LocksByFile.TryGetValue(moved, out List<ServerArbitratedHeldLock>? existing))
                    {
                        existing.AddRange(locks);
                    }
                    else
                    {
                        _LocksByFile[moved] = locks;
                    }
                }
            }

            return Task.CompletedTask;
        }

        private static ulong End(NfsLockRange range)
        {
            if (range.Length == 0UL || range.Length == ulong.MaxValue || range.Length > ulong.MaxValue - range.Offset)
            {
                return ulong.MaxValue;
            }

            return range.Offset + range.Length;
        }

        /// <summary>
        /// Adds the lock and, as POSIX fcntl does, merges it with the owner's locks of the same type that touch it, so a
        /// LOCKT or a denied LOCK reports the whole range the owner holds (RFC 7530 16.10.4, 16.11).
        /// </summary>
        private static void AddMerged(List<ServerArbitratedHeldLock> locks, ServerArbitratedHeldLock added)
        {
            ulong start = added.Start;
            ulong end = added.End;
            for (int index = locks.Count - 1; index >= 0; index--)
            {
                ServerArbitratedHeldLock held = locks[index];
                if (held.OwnerKey != added.OwnerKey || held.Exclusive != added.Exclusive || held.End < start || end < held.Start)
                {
                    continue;
                }

                locks.RemoveAt(index);
                start = Math.Min(start, held.Start);
                end = Math.Max(end, held.End);
            }

            locks.Add(new ServerArbitratedHeldLock(added.OwnerKey, added.Owner, start, end, added.Exclusive));
        }

        private static void Remove(List<ServerArbitratedHeldLock> locks, string ownerKey, ulong start, ulong end)
        {
            for (int index = locks.Count - 1; index >= 0; index--)
            {
                ServerArbitratedHeldLock held = locks[index];
                if (held.OwnerKey != ownerKey || held.End <= start || end <= held.Start)
                {
                    continue;
                }

                locks.RemoveAt(index);
                if (held.Start < start)
                {
                    locks.Add(new ServerArbitratedHeldLock(held.OwnerKey, held.Owner, held.Start, start, held.Exclusive));
                }

                if (end < held.End)
                {
                    locks.Add(new ServerArbitratedHeldLock(held.OwnerKey, held.Owner, end, held.End, held.Exclusive));
                }
            }
        }
    }
}
