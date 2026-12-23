namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Filehandle provider that persists identity-to-handle mappings across process restarts.
    /// </summary>
    /// <remarks>
    /// The mapping is saved to <see cref="StoragePath"/> after every change, so a handle resolves to the same object after
    /// a restart. Renames made through the server move the mapping with the object (and everything under it), a rename
    /// that replaces an object drops the replaced object's mapping, and removals drop the mapping, so a new object at a
    /// removed path gets a new handle. A file that clients still hold open when it is removed or replaced keeps its handle
    /// until the last open is closed, when the file system keeps it (see
    /// <see cref="Abstractions.Capabilities.INfsRemovedFileRetention"/>). The handles are therefore persistent
    /// (<see cref="HandlesArePersistent"/> is true; RFC 7530 and RFC 8881 section 4.2.2). Each change rewrites the whole
    /// mapping file; hosts with many objects use <see cref="DurableFileHandleProvider"/>, which appends to a log.
    /// </remarks>
    public sealed class PersistentMappingHandleProvider : IFileHandleProvider, IFileHandleLifecycle
    {
        private const string TemporarySuffix = ".tmp";
        private const byte HandleVersion = 0x01;
        private const int MinimumHandleLengthBytes = 9;
        private const int MaximumHandleLengthBytes = 65;

        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private PersistentHandleProviderState? _State;

        /// <summary>
        /// Initializes a new instance of the <see cref="PersistentMappingHandleProvider"/> class.
        /// </summary>
        /// <param name="storagePath">Path to the persisted mapping file.</param>
        /// <param name="randomHandleLengthBytes">
        /// Length of the random opaque payload appended after the provider version byte.
        /// Default value: <c>16</c>.
        /// Minimum value: <c>8</c>.
        /// Maximum value: <c>64</c>.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="storagePath"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="randomHandleLengthBytes"/> is outside the supported range.</exception>
        public PersistentMappingHandleProvider(string storagePath, int randomHandleLengthBytes = 16)
        {
            if (string.IsNullOrWhiteSpace(storagePath))
            {
                throw new ArgumentException("The persistent filehandle storage path must contain a non-empty value.", nameof(storagePath));
            }

            if (randomHandleLengthBytes < 8 || randomHandleLengthBytes > 64)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(randomHandleLengthBytes),
                    randomHandleLengthBytes,
                    "The persistent filehandle random payload length must be between 8 and 64 bytes.");
            }

            StoragePath = storagePath;
            RandomHandleLengthBytes = randomHandleLengthBytes;
        }

        /// <summary>
        /// Gets the path to the persisted mapping file.
        /// </summary>
        public string StoragePath { get; }

        /// <summary>
        /// Gets the length of the random opaque payload appended after the provider version byte.
        /// </summary>
        public int RandomHandleLengthBytes { get; }

        /// <summary>
        /// Gets a value indicating whether handles are persistent: true, because the mapping survives restarts and follows
        /// renames and removals made through the server. NFSv4 reports <c>FH4_PERSISTENT</c>.
        /// </summary>
        public bool HandlesArePersistent => true;

        /// <summary>
        /// Creates or reuses a stable filehandle for a target.
        /// </summary>
        /// <param name="request">Request context for the filehandle-creation operation.</param>
        /// <returns>The created or reused persistent filehandle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public async Task<NfsCreateFileHandleResponse> CreateAsync(NfsCreateFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            NfsFileHandleTarget target = request.Target;

            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);

            try
            {
                PersistentHandleProviderState state = await LoadStateAsync(request.CancellationToken).ConfigureAwait(false);
                string identityKey = BuildIdentityKey(target);

                if (state.IdentityToHandle.TryGetValue(identityKey, out string? handleKey))
                {
                    PersistentHandleTargetRecord existingRecord = state.HandleToTarget[handleKey];

                    if (!string.Equals(existingRecord.SourcePath, target.SourcePath, StringComparison.Ordinal)
                        || !string.Equals(existingRecord.ExportPath, target.ExportPath, StringComparison.Ordinal))
                    {
                        state.HandleToTarget[handleKey] = CreateRecord(target);
                        await SaveStateAsync(state, request.CancellationToken).ConfigureAwait(false);
                    }

                    return new NfsCreateFileHandleResponse(new NfsFileHandle(Convert.FromBase64String(handleKey)));
                }

                byte[] randomPayload = new byte[RandomHandleLengthBytes];
                string newHandleKey;

                do
                {
                    RandomNumberGenerator.Fill(randomPayload);
                    byte[] encodedHandle = new byte[randomPayload.Length + 1];
                    encodedHandle[0] = HandleVersion;
                    Buffer.BlockCopy(randomPayload, 0, encodedHandle, 1, randomPayload.Length);
                    newHandleKey = Convert.ToBase64String(encodedHandle);
                }
                while (state.HandleToTarget.ContainsKey(newHandleKey));

                state.IdentityToHandle[identityKey] = newHandleKey;
                state.HandleToTarget[newHandleKey] = CreateRecord(target);
                await SaveStateAsync(state, request.CancellationToken).ConfigureAwait(false);

                return new NfsCreateFileHandleResponse(new NfsFileHandle(Convert.FromBase64String(newHandleKey)));
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Resolves a previously created filehandle.
        /// </summary>
        /// <param name="request">Request context for the filehandle-resolution operation.</param>
        /// <returns>The resolved filehandle result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public async Task<NfsResolveFileHandleResponse> ResolveAsync(NfsResolveFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);

            try
            {
                ReadOnlySpan<byte> handleBytes = request.FileHandle.Bytes.Span;
                if (handleBytes.Length < MinimumHandleLengthBytes || handleBytes.Length > MaximumHandleLengthBytes || handleBytes[0] != HandleVersion)
                {
                    // Every handle this provider issues is the version byte and 8 to 64 random bytes.
                    return new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false) { IsMalformed = true });
                }

                PersistentHandleProviderState state = await LoadStateAsync(request.CancellationToken).ConfigureAwait(false);
                string handleKey = Convert.ToBase64String(request.FileHandle.ToArray());

                if (!state.HandleToTarget.TryGetValue(handleKey, out PersistentHandleTargetRecord? record))
                {
                    return new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false));
                }

                NfsFileHandleIdentity? stableIdentity = null;
                if (!string.IsNullOrWhiteSpace(record.IdentityScheme) || !string.IsNullOrWhiteSpace(record.IdentityValue))
                {
                    stableIdentity = new NfsFileHandleIdentity(record.IdentityScheme!, record.IdentityValue!);
                }

                NfsFileHandleTarget target = new NfsFileHandleTarget(
                    exportPath: record.ExportPath,
                    sourcePath: record.SourcePath,
                    stableIdentity: stableIdentity);

                return new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: true, target: target));
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Moves the mappings of the renamed object, and of everything under it, to the new path, and drops the mapping of
        /// an object the rename replaced. The change is saved before the task completes.
        /// </summary>
        /// <param name="request">The rename that took place.</param>
        /// <returns>A task that completes when the rename is recorded.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public async Task PathRenamedAsync(NfsFileHandlePathRenamedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                PersistentHandleProviderState state = await LoadStateAsync(request.CancellationToken).ConfigureAwait(false);
                bool changed = false;
                if (!string.Equals(request.SourcePath, request.DestinationPath, StringComparison.Ordinal))
                {
                    // RFC 7530 16.26.4 / RFC 8881 18.26.4: a rename over an existing name replaces that object, so its
                    // handles become stale. A replaced file that clients still hold open was already moved to its
                    // retained path by the server, so nothing names it here any more.
                    changed = RemovePaths(state, request.DestinationPath);
                    changed |= RebasePaths(state, request.SourcePath, request.DestinationPath);
                }

                if (changed)
                {
                    await SaveStateAsync(state, request.CancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Drops the mapping of the removed path and of every path under it; their handles become stale and are never
        /// issued again, because handles are random.
        /// </summary>
        /// <param name="request">The removal that took place.</param>
        /// <returns>A task that completes when the mapping file is written.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public async Task PathRemovedAsync(NfsFileHandlePathRemovedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                PersistentHandleProviderState state = await LoadStateAsync(request.CancellationToken).ConfigureAwait(false);
                if (RemovePaths(state, request.SourcePath))
                {
                    await SaveStateAsync(state, request.CancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _Gate.Release();
            }
        }

        private static string? Rebase(string path, string fromPath, string toPath)
        {
            if (string.Equals(path, fromPath, StringComparison.Ordinal))
            {
                return toPath;
            }

            if (path.Length > fromPath.Length && path.StartsWith(fromPath, StringComparison.Ordinal) && Internal.NfsSourcePath.IsSeparator(path[fromPath.Length]))
            {
                return toPath + path.Substring(fromPath.Length);
            }

            return null;
        }

        private static bool RemovePaths(PersistentHandleProviderState state, string removedPath)
        {
            bool changed = false;
            foreach (KeyValuePair<string, PersistentHandleTargetRecord> entry in new List<KeyValuePair<string, PersistentHandleTargetRecord>>(state.HandleToTarget))
            {
                if (Rebase(entry.Value.SourcePath, removedPath, removedPath) is null)
                {
                    continue;
                }

                state.IdentityToHandle.Remove(BuildIdentityKey(ToTarget(entry.Value)));
                state.HandleToTarget.Remove(entry.Key);
                changed = true;
            }

            return changed;
        }

        private static bool RebasePaths(PersistentHandleProviderState state, string fromPath, string toPath)
        {
            bool changed = false;
            foreach (KeyValuePair<string, PersistentHandleTargetRecord> entry in new List<KeyValuePair<string, PersistentHandleTargetRecord>>(state.HandleToTarget))
            {
                string? rebased = Rebase(entry.Value.SourcePath, fromPath, toPath);
                if (rebased is null)
                {
                    continue;
                }

                string oldIdentityKey = BuildIdentityKey(ToTarget(entry.Value));
                PersistentHandleTargetRecord moved = new PersistentHandleTargetRecord
                {
                    ExportPath = entry.Value.ExportPath,
                    SourcePath = rebased,
                    IdentityScheme = entry.Value.IdentityScheme,
                    IdentityValue = entry.Value.IdentityValue,
                };

                if (state.IdentityToHandle.TryGetValue(oldIdentityKey, out string? mapped) && string.Equals(mapped, entry.Key, StringComparison.Ordinal))
                {
                    state.IdentityToHandle.Remove(oldIdentityKey);
                }

                state.IdentityToHandle[BuildIdentityKey(ToTarget(moved))] = entry.Key;
                state.HandleToTarget[entry.Key] = moved;
                changed = true;
            }

            return changed;
        }

        private static NfsFileHandleTarget ToTarget(PersistentHandleTargetRecord record)
        {
            NfsFileHandleIdentity? stableIdentity = string.IsNullOrWhiteSpace(record.IdentityScheme) && string.IsNullOrWhiteSpace(record.IdentityValue)
                ? null
                : new NfsFileHandleIdentity(record.IdentityScheme!, record.IdentityValue!);
            return new NfsFileHandleTarget(record.ExportPath, record.SourcePath, stableIdentity);
        }

        private static string BuildIdentityKey(NfsFileHandleTarget target)
        {
            if (target.StableIdentity is null)
            {
                return string.Concat("path:", target.ExportPath, "\u001f", target.SourcePath);
            }

            return string.Concat(
                "identity:",
                target.ExportPath,
                "\u001f",
                target.StableIdentity.Scheme,
                "\u001f",
                target.StableIdentity.Value);
        }

        private static PersistentHandleTargetRecord CreateRecord(NfsFileHandleTarget target)
        {
            return new PersistentHandleTargetRecord
            {
                ExportPath = target.ExportPath,
                SourcePath = target.SourcePath,
                IdentityScheme = target.StableIdentity?.Scheme,
                IdentityValue = target.StableIdentity?.Value,
            };
        }

        private async Task<PersistentHandleProviderState> LoadStateAsync(CancellationToken cancellationToken)
        {
            if (_State is not null)
            {
                return _State;
            }

            if (!File.Exists(StoragePath))
            {
                _State = new PersistentHandleProviderState();
                return _State;
            }

            string content = await File.ReadAllTextAsync(StoragePath, cancellationToken).ConfigureAwait(false);
            PersistentHandleProviderState? state = JsonSerializer.Deserialize(content, PersistentHandleProviderJsonContext.Default.PersistentHandleProviderState);

            if (state is null)
            {
                throw new InvalidOperationException("The persistent filehandle mapping file '" + StoragePath + "' could not be deserialized.");
            }

            state.EnsureInitialized();
            _State = state;
            return _State;
        }

        private async Task SaveStateAsync(PersistentHandleProviderState state, CancellationToken cancellationToken)
        {
            string? directoryPath = Path.GetDirectoryName(StoragePath);
            if (!string.IsNullOrWhiteSpace(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            // Written beside the mapping file, flushed to stable storage, then moved over it, so a crash leaves the old
            // mapping or the new one, never a torn file.
            string content = JsonSerializer.Serialize(state, PersistentHandleProviderJsonContext.Default.PersistentHandleProviderState);
            string temporaryPath = StoragePath + TemporarySuffix;
            using (FileStream stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, StoragePath, overwrite: true);
        }
    }
}
