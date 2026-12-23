namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Filehandle provider whose handles are persistent (RFC 7530 section 4.2.2, RFC 8881 section 4.2.2): each handle
    /// names one object for that object's lifetime, across server restarts, renames through the server, and any path
    /// length. Handles are <see cref="HandleLengthBytes"/> bytes, within the NFSv3 and NFSv4 limits.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The provider keeps a tree of namespace nodes and the handles that name them in a state directory the host chooses:
    /// an append-only log that is flushed to stable storage before a new handle is returned, and an on-disk hash index
    /// with a bounded cache, so memory does not grow with the number of handles. A torn log tail is cut off and an index
    /// that was not closed cleanly is rebuilt from the log when the provider starts. Dead records are compacted away;
    /// handle ids are never reused.
    /// </para>
    /// <para>
    /// The server tells the provider about renames and removals made through it (<see cref="IFileHandleLifecycle"/>).
    /// Changes made on the host directly, outside the server, are not seen: a handle then names whatever is at its
    /// recorded path. One provider owns a state directory at a time; a second provider on the same directory, in this or
    /// another process, fails to start. Dispose the provider when the server stops so the index is closed cleanly.
    /// </para>
    /// <para>
    /// Handles carry a truncated HMAC under a secret kept in the state directory (<see cref="SecretFileName"/>), so a
    /// client cannot name a handle id it was not given. Handles issued by the <see cref="IntrinsicHandleProvider"/> given
    /// to <see cref="DurableFileHandleProvider(string, IntrinsicHandleProvider)"/> (one made with the secret the server
    /// used before switching to this provider) still resolve as they did, so mounted clients survive the switch. This
    /// type is thread safe.
    /// </para>
    /// </remarks>
    public sealed class DurableFileHandleProvider : IFileHandleProvider, IFileHandleLifecycle, IDisposable
    {
        /// <summary>
        /// The length of every handle this provider issues: a six-byte prefix, a 64-bit handle id, and a 96-bit truncated
        /// HMAC-SHA256 of the prefix and id under the secret kept in the state directory (<see cref="SecretFileName"/>).
        /// </summary>
        public const int HandleLengthBytes = 26;

        /// <summary>
        /// The name of the file in the state directory that holds the secret handles are authenticated with. It is created
        /// with a random secret when missing; a handle made under another secret is not found.
        /// </summary>
        public const string SecretFileName = "handles.key";

        private const int IdLengthBytes = 8;
        private const string HandlePrefix = "ONFSH3";
        private static readonly byte[] _Prefix = Encoding.ASCII.GetBytes(HandlePrefix);

        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private readonly IntrinsicHandleProvider _Legacy;
        private readonly DurableHandleStore _Store;
        private readonly byte[] _Secret;
        private bool _Disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="DurableFileHandleProvider"/> class and opens its state.
        /// </summary>
        /// <param name="stateDirectory">
        /// Directory that holds the provider's state. It is created when missing. It must be on stable storage that
        /// outlives the server process, and must not be shared with another provider or exported.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="stateDirectory"/> is null, empty, or whitespace.</exception>
        /// <exception cref="InvalidOperationException">Thrown when another provider holds the state directory.</exception>
        /// <exception cref="IOException">Thrown when the state cannot be read or written.</exception>
        /// <exception cref="InvalidDataException">Thrown when the state files are not durable filehandle state.</exception>
        public DurableFileHandleProvider(string stateDirectory)
            : this(stateDirectory, new IntrinsicHandleProvider(), DurableHandleStore.DefaultCacheCapacity, DurableHandleStore.DefaultCompactionMinimumRecords)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DurableFileHandleProvider"/> class and opens its state; handles
        /// issued by <paramref name="legacyHandles"/> (for example an <see cref="IntrinsicHandleProvider"/> made with the
        /// secret the server used before it switched to this provider) keep resolving.
        /// </summary>
        /// <param name="stateDirectory">
        /// Directory that holds the provider's state. It is created when missing. It must be on stable storage that
        /// outlives the server process, and must not be shared with another provider or exported.
        /// </param>
        /// <param name="legacyHandles">The provider that resolves handles this provider did not issue.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="stateDirectory"/> is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="legacyHandles"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when another provider holds the state directory.</exception>
        /// <exception cref="IOException">Thrown when the state cannot be read or written.</exception>
        /// <exception cref="InvalidDataException">Thrown when the state files are not durable filehandle state.</exception>
        public DurableFileHandleProvider(string stateDirectory, IntrinsicHandleProvider legacyHandles)
            : this(stateDirectory, legacyHandles, DurableHandleStore.DefaultCacheCapacity, DurableHandleStore.DefaultCompactionMinimumRecords)
        {
        }

        internal DurableFileHandleProvider(string stateDirectory, int cacheCapacity, long compactionMinimumRecords)
            : this(stateDirectory, new IntrinsicHandleProvider(), cacheCapacity, compactionMinimumRecords)
        {
        }

        internal DurableFileHandleProvider(string stateDirectory, IntrinsicHandleProvider legacyHandles, int cacheCapacity, long compactionMinimumRecords)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
            ArgumentNullException.ThrowIfNull(legacyHandles);
            _Legacy = legacyHandles;
            StateDirectory = Path.GetFullPath(stateDirectory);
            _Store = DurableHandleStore.Open(StateDirectory, cacheCapacity, compactionMinimumRecords);
            try
            {
                // The store holds the directory's lock, so no other provider creates the secret at the same time.
                _Secret = IntrinsicHandleProvider.LoadOrCreateSecretFile(Path.Combine(StateDirectory, SecretFileName));
            }
            catch
            {
                _Store.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Gets the full path of the state directory.
        /// </summary>
        public string StateDirectory { get; }

        /// <summary>
        /// Gets a value indicating whether handles are persistent: always true for this provider.
        /// </summary>
        public bool HandlesArePersistent => true;

        internal long StoreRecordCount => _Store.RecordCount;

        internal long StoreLogLength => _Store.LogLength;

        internal int StoreCachedEntries => _Store.CachedEntries;

        internal int StoreMaximumCachedEntries => _Store.MaximumCachedEntries;

        internal long StoreCompactionCount => _Store.CompactionCount;

        /// <summary>
        /// Returns the handle of a target, issuing and durably recording a new one the first time the target is seen.
        /// </summary>
        /// <param name="request">Request context for the filehandle-creation operation.</param>
        /// <returns>The handle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when the provider has been disposed.</exception>
        public async Task<NfsCreateFileHandleResponse> CreateAsync(NfsCreateFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            NfsFileHandleTarget target = request.Target;
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                ulong handleId = _Store.GetOrCreateHandle(
                    target.ExportPath,
                    target.SourcePath,
                    target.StableIdentity?.Scheme ?? string.Empty,
                    target.StableIdentity?.Value ?? string.Empty);
                byte[] handle = new byte[HandleLengthBytes];
                _Prefix.CopyTo(handle, 0);
                BinaryPrimitives.WriteUInt64BigEndian(handle.AsSpan(_Prefix.Length), handleId);
                ComputeMac(handle.AsSpan(0, _Prefix.Length + IdLengthBytes)).AsSpan(0, HandleLengthBytes - _Prefix.Length - IdLengthBytes)
                    .CopyTo(handle.AsSpan(_Prefix.Length + IdLengthBytes));
                return new NfsCreateFileHandleResponse(new NfsFileHandle(handle));
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Resolves a handle to the current path of the object it names; a handle of a removed object is not found.
        /// </summary>
        /// <param name="request">Request context for the filehandle-resolution operation.</param>
        /// <returns>The resolution.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when the provider has been disposed.</exception>
        public async Task<NfsResolveFileHandleResponse> ResolveAsync(NfsResolveFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            ReadOnlyMemory<byte> bytes = request.FileHandle.Bytes;
            if (bytes.Length != HandleLengthBytes || !bytes.Span.Slice(0, _Prefix.Length).SequenceEqual(_Prefix))
            {
                return await _Legacy.ResolveAsync(request).ConfigureAwait(false);
            }

            // Handle ids are sequential; the HMAC keeps a client from naming an id it was never given.
            byte[] expected = ComputeMac(bytes.Span.Slice(0, _Prefix.Length + IdLengthBytes));
            if (!CryptographicOperations.FixedTimeEquals(
                expected.AsSpan(0, HandleLengthBytes - _Prefix.Length - IdLengthBytes),
                bytes.Span.Slice(_Prefix.Length + IdLengthBytes)))
            {
                return new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false));
            }

            ulong handleId = BinaryPrimitives.ReadUInt64BigEndian(bytes.Span.Slice(_Prefix.Length, IdLengthBytes));
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                NfsFileHandleTarget? target = _Store.Resolve(handleId);
                return new NfsResolveFileHandleResponse(target is null
                    ? new NfsFileHandleResolution(found: false)
                    : new NfsFileHandleResolution(found: true, target: target));
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Moves the renamed object, and everything under it, to its new path, and makes handles of a replaced object stale.
        /// </summary>
        /// <param name="request">The rename that took place.</param>
        /// <returns>A task that completes when the rename is recorded durably.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when the provider has been disposed.</exception>
        public async Task PathRenamedAsync(NfsFileHandlePathRenamedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                _Store.Renamed(request.SourcePath, request.DestinationPath);
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Makes the handles of the removed object, and of anything under it, stale.
        /// </summary>
        /// <param name="request">The removal that took place.</param>
        /// <returns>A task that completes when the removal is recorded durably.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when the provider has been disposed.</exception>
        public async Task PathRemovedAsync(NfsFileHandlePathRemovedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            await _Gate.WaitAsync(request.CancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                _Store.Removed(request.SourcePath);
            }
            finally
            {
                _Gate.Release();
            }
        }

        /// <summary>
        /// Closes the state cleanly and releases the state directory.
        /// </summary>
        public void Dispose()
        {
            _Gate.Wait();
            try
            {
                if (_Disposed)
                {
                    return;
                }

                _Disposed = true;
                _Store.Dispose();
            }
            finally
            {
                _Gate.Release();
            }
        }

        private byte[] ComputeMac(ReadOnlySpan<byte> prefixAndId)
        {
            return HMACSHA256.HashData(_Secret, prefixAndId);
        }
    }
}
