namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    /// <summary>
    /// Keeps a file that clients hold open reachable through its filehandle after the server removes it or replaces it
    /// by a rename, until the last open and lock on it are released (RFC 7530 sections 4.2.3 and 16.16, RFC 8881
    /// sections 4.2.3 and 18.25), and moves open and lock state along with objects the server renames.
    /// </summary>
    internal sealed class NfsRemovedFileCoordinator
    {
        private readonly INfsRemovedFileRetention? _Retention;
        private readonly IFileHandleLifecycle? _Lifecycle;
        private readonly Func<NfsStateSettings> _StateSettings;
        private readonly object _ParticipantsSync = new object();
        private readonly List<WeakReference<INfsFileStateParticipant>> _Participants = new List<WeakReference<INfsFileStateParticipant>>();
        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, string> _Retained = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly NfsSourcePathLockTable _Names = new NfsSourcePathLockTable();
        private int _RetainedCount;
        private long _AppliedMoveSequence;

        internal NfsRemovedFileCoordinator(INfsRemovedFileRetention? retention, IFileHandleLifecycle? lifecycle, Func<NfsStateSettings> stateSettings)
        {
            ArgumentNullException.ThrowIfNull(stateSettings);
            _Retention = lifecycle is null ? null : retention;
            _Lifecycle = lifecycle;
            _StateSettings = stateSettings;
        }

        internal bool RetainsRemovedFiles => _Retention is not null;

        internal int RetainedFileCount => Volatile.Read(ref _RetainedCount);

        internal void Register(INfsFileStateParticipant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);
            lock (_ParticipantsSync)
            {
                _Participants.RemoveAll(static reference => !reference.TryGetTarget(out _));
                _Participants.Add(new WeakReference<INfsFileStateParticipant>(participant));
            }
        }

        /// <summary>
        /// Holds names while an OPEN resolves a name and records its state, or while a REMOVE or RENAME checks for open
        /// state and removes or replaces the entry, so the two are serialized (see <see cref="NfsSourcePathLockTable"/>).
        /// Holds nothing when removed files are not kept, because then no open keeps a removed file anyway.
        /// </summary>
        internal async Task<NfsSourcePathLock> LockNamesAsync(IReadOnlyList<string?> sourcePaths, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sourcePaths);
            if (_Retention is null)
            {
                return NfsSourcePathLock.None;
            }

            return await _Names.AcquireAsync(sourcePaths, cancellationToken).ConfigureAwait(false);
        }

        internal bool IsRetainedPath(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            if (RetainedFileCount == 0)
            {
                return false;
            }

            lock (_Retained)
            {
                return _Retained.ContainsKey(sourcePath);
            }
        }

        /// <summary>
        /// Called before the server removes or replaces the regular file at <paramref name="sourcePath"/>. When open
        /// state or a lock still refers to it and the host can keep it, the host keeps it at a retained path, and the
        /// file's handles and state move there. Returns the retained path, or null when the file was not kept.
        /// </summary>
        internal async Task<string?> RetainIfHeldAsync(string sourcePath, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            if (_Retention is null || _Lifecycle is null)
            {
                return null;
            }

            if (!await IsHeldAsync(sourcePath, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                NfsRetainRemovedFileResponse response = await _Retention.RetainRemovedFileAsync(
                    new NfsRetainRemovedFileRequest(sourcePath, cancellationToken)).ConfigureAwait(false);
                string? retainedPath = response?.RetainedSourcePath;
                if (retainedPath is null)
                {
                    return null;
                }

                try
                {
                    await _Lifecycle.PathRenamedAsync(
                        new NfsFileHandlePathRenamedRequest(sourcePath, retainedPath, replacedDestination: false, cancellationToken)).ConfigureAwait(false);
                    await MoveStateUnlockedAsync(sourcePath, retainedPath, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await _Retention.ReleaseRemovedFileAsync(new NfsReleaseRemovedFileRequest(retainedPath, CancellationToken.None)).ConfigureAwait(false);
                    throw;
                }

                lock (_Retained)
                {
                    _Retained[retainedPath] = sourcePath;
                    Volatile.Write(ref _RetainedCount, _Retained.Count);
                }

                return retainedPath;
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Undoes <see cref="RetainIfHeldAsync"/> after the removal or rename it prepared for failed: the file, which
        /// still has its name, gets its handles and state back.
        /// </summary>
        internal async Task UndoRetainAsync(string sourcePath, string retainedPath, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            ArgumentException.ThrowIfNullOrEmpty(retainedPath);
            if (_Retention is null || _Lifecycle is null)
            {
                return;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                lock (_Retained)
                {
                    _Retained.Remove(retainedPath);
                    Volatile.Write(ref _RetainedCount, _Retained.Count);
                }

                await _Lifecycle.PathRenamedAsync(
                    new NfsFileHandlePathRenamedRequest(retainedPath, sourcePath, replacedDestination: false, cancellationToken)).ConfigureAwait(false);
                await MoveStateUnlockedAsync(retainedPath, sourcePath, cancellationToken).ConfigureAwait(false);
                await _Retention.ReleaseRemovedFileAsync(new NfsReleaseRemovedFileRequest(retainedPath, cancellationToken)).ConfigureAwait(false);
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Moves open and lock state after the server renamed an object, so the state keeps naming the object.
        /// </summary>
        internal async Task MoveStateAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(fromSourcePath);
            ArgumentException.ThrowIfNullOrEmpty(toSourcePath);
            if (NfsStateSourcePaths.AreSamePath(fromSourcePath, toSourcePath))
            {
                return;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await MoveStateUnlockedAsync(fromSourcePath, toSourcePath, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Releases every retained file no open or lock refers to any more. Its handles become stale.
        /// </summary>
        internal async Task ReleaseUnreferencedAsync(CancellationToken cancellationToken)
        {
            await ApplyMovesOfOtherInstancesAsync(cancellationToken).ConfigureAwait(false);
            if (RetainedFileCount == 0 || _Retention is null || _Lifecycle is null)
            {
                return;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                List<string> retainedPaths;
                lock (_Retained)
                {
                    retainedPaths = new List<string>(_Retained.Keys);
                }

                for (int index = 0; index < retainedPaths.Count; index++)
                {
                    string retainedPath = retainedPaths[index];
                    if (await IsHeldAsync(retainedPath, cancellationToken).ConfigureAwait(false))
                    {
                        continue;
                    }

                    lock (_Retained)
                    {
                        _Retained.Remove(retainedPath);
                        Volatile.Write(ref _RetainedCount, _Retained.Count);
                    }

                    await _Retention.ReleaseRemovedFileAsync(new NfsReleaseRemovedFileRequest(retainedPath, cancellationToken)).ConfigureAwait(false);
                    await _Lifecycle.PathRemovedAsync(new NfsFileHandlePathRemovedRequest(retainedPath, cancellationToken)).ConfigureAwait(false);
                }
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// With a shared store, moves the in-memory state of this instance's clients along with renames and kept files
        /// other instances recorded, so those clients' stateids keep naming the object.
        /// </summary>
        internal async Task ApplyMovesOfOtherInstancesAsync(CancellationToken cancellationToken)
        {
            NfsStateSettings settings = _StateSettings();
            if (settings.Store is null)
            {
                return;
            }

            IReadOnlyList<NfsStateSourcePathMove> moves = await settings.Store.GetSourcePathMovesAsync(Interlocked.Read(ref _AppliedMoveSequence), cancellationToken).ConfigureAwait(false);
            if (moves.Count == 0)
            {
                return;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                List<INfsFileStateParticipant> participants = SnapshotParticipants();
                for (int index = 0; index < moves.Count; index++)
                {
                    NfsStateSourcePathMove move = moves[index];
                    if (move.Sequence <= Interlocked.Read(ref _AppliedMoveSequence))
                    {
                        continue;
                    }

                    if (!string.Equals(move.InstanceId, settings.InstanceId, StringComparison.Ordinal))
                    {
                        for (int participant = 0; participant < participants.Count; participant++)
                        {
                            await participants[participant].MoveSourcePathStateAsync(move.FromSourcePath, move.ToSourcePath, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    Interlocked.Exchange(ref _AppliedMoveSequence, move.Sequence);
                }
            }
            finally
            {
                _Gate.Release();
            }
        }

        private async Task<bool> IsHeldAsync(string sourcePath, CancellationToken cancellationToken)
        {
            List<INfsFileStateParticipant> participants = SnapshotParticipants();
            for (int index = 0; index < participants.Count; index++)
            {
                if (participants[index].HoldsStateForSourcePath(sourcePath))
                {
                    return true;
                }
            }

            INfsStateStore store = _StateSettings().ResolvedStore;
            return await store.HasStateForSourcePathAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        }

        private async Task MoveStateUnlockedAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken)
        {
            List<INfsFileStateParticipant> participants = SnapshotParticipants();
            for (int index = 0; index < participants.Count; index++)
            {
                await participants[index].MoveSourcePathStateAsync(fromSourcePath, toSourcePath, cancellationToken).ConfigureAwait(false);
            }

            NfsStateSettings settings = _StateSettings();
            await settings.ResolvedStore.MoveSourcePathStateAsync(fromSourcePath, toSourcePath, settings.InstanceId, cancellationToken).ConfigureAwait(false);
        }

        private List<INfsFileStateParticipant> SnapshotParticipants()
        {
            List<INfsFileStateParticipant> participants = new List<INfsFileStateParticipant>();
            lock (_ParticipantsSync)
            {
                for (int index = 0; index < _Participants.Count; index++)
                {
                    if (_Participants[index].TryGetTarget(out INfsFileStateParticipant? participant))
                    {
                        participants.Add(participant);
                    }
                }
            }

            return participants;
        }
    }
}
