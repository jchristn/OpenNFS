namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Collections.Generic;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Filehandle provider that intrinsically encodes the target into the handle payload.
    /// </summary>
    /// <remarks>
    /// A filehandle may be at most 64 bytes on NFSv3 (<c>NFS3_FHSIZE</c>, RFC 1813 section 2.5) and 128 bytes on NFSv4
    /// (<c>NFS4_FHSIZE</c>, RFC 7530 section 4.2.1), and the same handle is used for every protocol version. When the encoded
    /// target fits in <see cref="InlineHandleLimitBytes"/> bytes it is the handle, so the handle needs no server state and
    /// survives a restart. A longer target (a deep path) gets a digest handle of <see cref="DigestHandleLengthBytes"/>
    /// bytes, a prefix and the SHA-256 of the encoded target, recorded in this provider's memory, which holds at most
    /// <see cref="MaximumDigestTargets"/> of them (the least recently used are dropped). A digest handle is unknown after a
    /// restart or once dropped, and a path handle names the path, not the object, so it no longer names a renamed object.
    /// These handles are therefore volatile (RFC 7530 section 4.2.3): <see cref="HandlesArePersistent"/> is false and NFSv4
    /// reports <c>FH4_VOLATILE_ANY</c>. NFSv3 has no volatile handles, so NFSv3 clients of paths too long for a path handle
    /// are not supported by this provider. Hosts that need persistent handles use <see cref="DurableFileHandleProvider"/>.
    /// This type is thread safe.
    /// </remarks>
    public sealed class IntrinsicHandleProvider : IFileHandleProvider, IFileHandleLifecycle
    {
        /// <summary>
        /// The longest encoded target that is placed in the handle itself: the NFSv3 filehandle limit.
        /// </summary>
        public const int InlineHandleLimitBytes = 64;

        /// <summary>
        /// The length of a digest handle: a six-byte prefix and a 32-byte SHA-256 digest.
        /// </summary>
        public const int DigestHandleLengthBytes = 38;

        /// <summary>
        /// The most digest handles one provider remembers.
        /// </summary>
        public const int MaximumDigestTargets = 65536;

        private const string Prefix = "ONFSH1";
        private const string DigestPrefix = "ONFSH2";

        private readonly object _DigestGate = new object();
        private Dictionary<string, NfsFileHandleTarget> _CurrentDigests = new Dictionary<string, NfsFileHandleTarget>(StringComparer.Ordinal);
        private Dictionary<string, NfsFileHandleTarget> _PreviousDigests = new Dictionary<string, NfsFileHandleTarget>(StringComparer.Ordinal);

        /// <summary>
        /// Gets the default intrinsic filehandle provider instance.
        /// </summary>
        public static IntrinsicHandleProvider Default { get; } = new IntrinsicHandleProvider();

        /// <summary>
        /// Initializes a new instance of the <see cref="IntrinsicHandleProvider"/> class.
        /// </summary>
        /// <param name="maximumHandleLengthBytes">
        /// Maximum filehandle length in bytes. Handles are never longer than <see cref="InlineHandleLimitBytes"/>; a smaller
        /// value lowers the inline limit, and a value below <see cref="DigestHandleLengthBytes"/> makes targets that do not
        /// fit inline fail.
        /// Default value: <c>1024</c>.
        /// Minimum value: <c>32</c>.
        /// Maximum value: <c>65535</c>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumHandleLengthBytes"/> is outside the supported range.</exception>
        public IntrinsicHandleProvider(int maximumHandleLengthBytes = 1024)
        {
            if (maximumHandleLengthBytes < 32 || maximumHandleLengthBytes > 65535)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumHandleLengthBytes),
                    maximumHandleLengthBytes,
                    "The intrinsic filehandle maximum length must be between 32 and 65535 bytes.");
            }

            MaximumHandleLengthBytes = maximumHandleLengthBytes;
        }

        /// <summary>
        /// Gets the maximum intrinsic filehandle payload length in bytes.
        /// </summary>
        public int MaximumHandleLengthBytes { get; }

        /// <summary>
        /// Gets a value indicating whether handles are persistent: false, because digest handles do not survive a restart
        /// and path handles do not follow a rename.
        /// </summary>
        public bool HandlesArePersistent => false;

        internal int RememberedDigestCount
        {
            get
            {
                lock (_DigestGate)
                {
                    return _CurrentDigests.Count + _PreviousDigests.Count;
                }
            }
        }

        /// <summary>
        /// Creates or reuses a stable filehandle for a target.
        /// </summary>
        /// <param name="request">Request context for the filehandle-creation operation.</param>
        /// <returns>The created intrinsic filehandle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the encoded intrinsic filehandle would exceed the configured maximum length.</exception>
        public Task<NfsCreateFileHandleResponse> CreateAsync(NfsCreateFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            NfsFileHandleTarget target = request.Target;

            string stableIdentityScheme = target.StableIdentity?.Scheme ?? string.Empty;
            string stableIdentityValue = target.StableIdentity?.Value ?? string.Empty;
            string payload = string.Concat(
                Prefix,
                "\0",
                target.ExportPath,
                "\0",
                target.SourcePath,
                "\0",
                stableIdentityScheme,
                "\0",
                stableIdentityValue);
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);

            if (payloadBytes.Length <= Math.Min(InlineHandleLimitBytes, MaximumHandleLengthBytes))
            {
                return Task.FromResult(new NfsCreateFileHandleResponse(new NfsFileHandle(payloadBytes)));
            }

            if (DigestHandleLengthBytes > MaximumHandleLengthBytes)
            {
                throw new InvalidOperationException(
                    "The intrinsic filehandle for export path '" + target.ExportPath + "' and source path '" + target.SourcePath + "' exceeded the configured maximum length of " + MaximumHandleLengthBytes + " bytes.");
            }

            byte[] digest = SHA256.HashData(payloadBytes);
            byte[] handleBytes = new byte[DigestHandleLengthBytes];
            Encoding.ASCII.GetBytes(DigestPrefix, 0, DigestPrefix.Length, handleBytes, 0);
            Buffer.BlockCopy(digest, 0, handleBytes, DigestPrefix.Length, digest.Length);
            RememberDigest(Convert.ToHexString(digest), target);
            return Task.FromResult(new NfsCreateFileHandleResponse(new NfsFileHandle(handleBytes)));
        }

        /// <summary>
        /// Resolves a previously created filehandle.
        /// </summary>
        /// <param name="request">Request context for the filehandle-resolution operation.</param>
        /// <returns>The resolved filehandle result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public Task<NfsResolveFileHandleResponse> ResolveAsync(NfsResolveFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();

            ReadOnlySpan<byte> handleBytes = request.FileHandle.Bytes.Span;
            if (handleBytes.Length == DigestHandleLengthBytes
                && handleBytes.Slice(0, DigestPrefix.Length).SequenceEqual(Encoding.ASCII.GetBytes(DigestPrefix)))
            {
                string digestKey = Convert.ToHexString(handleBytes.Slice(DigestPrefix.Length));
                NfsFileHandleTarget? digestTarget = FindDigest(digestKey);
                return Task.FromResult(new NfsResolveFileHandleResponse(
                    digestTarget is not null
                        ? new NfsFileHandleResolution(found: true, target: digestTarget)
                        : new NfsFileHandleResolution(found: false)));
            }

            string payload = Encoding.UTF8.GetString(handleBytes);
            string[] components = payload.Split('\0');

            if (components.Length != 5 || !string.Equals(components[0], Prefix, StringComparison.Ordinal))
            {
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false)));
            }

            // The bytes come from the client: a handle whose fields could not have been written by CreateAsync (an empty or
            // relative export path, an empty source path, half of a stable identity) names nothing.
            bool hasScheme = !string.IsNullOrWhiteSpace(components[3]);
            bool hasValue = !string.IsNullOrWhiteSpace(components[4]);
            if (string.IsNullOrWhiteSpace(components[1])
                || !components[1].StartsWith("/", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(components[2])
                || hasScheme != hasValue)
            {
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false)));
            }

            NfsFileHandleIdentity? stableIdentity = null;
            if (hasScheme)
            {
                stableIdentity = new NfsFileHandleIdentity(components[3], components[4]);
            }

            NfsFileHandleTarget target = new NfsFileHandleTarget(
                exportPath: components[1],
                sourcePath: components[2],
                stableIdentity: stableIdentity);

            return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: true, target: target)));
        }

        /// <summary>
        /// Does nothing: path handles name paths, so there is nothing to move.
        /// </summary>
        /// <param name="request">The rename that took place.</param>
        /// <returns>A completed task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public Task PathRenamedAsync(NfsFileHandlePathRenamedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Does nothing: path handles name paths, so there is nothing to drop.
        /// </summary>
        /// <param name="request">The removal that took place.</param>
        /// <returns>A completed task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public Task PathRemovedAsync(NfsFileHandlePathRemovedRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.CompletedTask;
        }

        private void RememberDigest(string key, NfsFileHandleTarget target)
        {
            lock (_DigestGate)
            {
                _CurrentDigests[key] = target;
                if (_CurrentDigests.Count >= MaximumDigestTargets / 2)
                {
                    // Two generations bound memory: the older one is dropped whole when the newer fills.
                    _PreviousDigests = _CurrentDigests;
                    _CurrentDigests = new Dictionary<string, NfsFileHandleTarget>(StringComparer.Ordinal);
                }
            }
        }

        private NfsFileHandleTarget? FindDigest(string key)
        {
            lock (_DigestGate)
            {
                if (_CurrentDigests.TryGetValue(key, out NfsFileHandleTarget? current))
                {
                    return current;
                }

                if (_PreviousDigests.TryGetValue(key, out NfsFileHandleTarget? previous))
                {
                    RememberDigest(key, previous);
                    return previous;
                }

                return null;
            }
        }
    }
}
