namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Collections.Generic;
    using System.IO;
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
    /// (<c>NFS4_FHSIZE</c>, RFC 7530 section 4.2.1), and the same handle is used for every protocol version. Every handle
    /// is authenticated with HMAC-SHA256 under the provider's secret, so a client cannot forge a handle that names a path
    /// the server never handed out. When the encoded target and its <see cref="AuthenticatorLengthBytes"/>-byte truncated
    /// HMAC fit in <see cref="InlineHandleLimitBytes"/> bytes they are the handle, so the handle needs no server state and
    /// survives a restart of a server that keeps its secret. A longer target (a deep path) gets a digest handle of
    /// <see cref="DigestHandleLengthBytes"/> bytes, a prefix and the full HMAC-SHA256 of the encoded target, recorded in
    /// this provider's memory, which holds at most <see cref="MaximumDigestTargets"/> of them (the least recently used are
    /// dropped). A handle whose HMAC does not verify, for example one made under another secret, is not found, and the
    /// server answers it as stale. The secret is given to the constructor; the parameterless constructor and
    /// <see cref="Default"/> use a random secret, so their handles are stale after a restart. A digest handle is unknown after a
    /// restart or once dropped, and a path handle names the path, not the object, so it no longer names a renamed object.
    /// These handles are therefore volatile (RFC 7530 section 4.2.3): <see cref="HandlesArePersistent"/> is false and NFSv4
    /// reports <c>FH4_VOLATILE_ANY</c>. NFSv3 has no volatile handles, so NFSv3 clients of paths too long for a path handle
    /// are not supported by this provider. Hosts that need persistent handles use <see cref="DurableFileHandleProvider"/>.
    /// This type is thread safe.
    /// </remarks>
    public sealed class IntrinsicHandleProvider : IFileHandleProvider, IFileHandleLifecycle
    {
        /// <summary>
        /// The longest inline handle, the encoded target followed by its truncated HMAC: the NFSv3 filehandle limit.
        /// </summary>
        public const int InlineHandleLimitBytes = 64;

        /// <summary>
        /// The length of the truncated HMAC-SHA256 that ends every inline handle (96 bits).
        /// </summary>
        public const int AuthenticatorLengthBytes = 12;

        /// <summary>
        /// The length of a digest handle: a six-byte prefix and a 32-byte HMAC-SHA256 digest.
        /// </summary>
        public const int DigestHandleLengthBytes = 38;

        /// <summary>
        /// The shortest secret accepted, in bytes.
        /// </summary>
        public const int MinimumSecretLengthBytes = 16;

        /// <summary>
        /// The longest secret accepted, in bytes.
        /// </summary>
        public const int MaximumSecretLengthBytes = 64;

        /// <summary>
        /// The length of a secret made by <see cref="CreateSecret"/> and <see cref="LoadOrCreateSecretFile"/>, in bytes.
        /// </summary>
        public const int GeneratedSecretLengthBytes = 32;

        /// <summary>
        /// The most digest handles one provider remembers.
        /// </summary>
        public const int MaximumDigestTargets = 65536;

        private const string Prefix = "ONFSH1";
        private const string DigestPrefix = "ONFSH2";
        private const byte InlineDomain = 0x01;
        private const byte DigestDomain = 0x02;

        private static readonly byte[] _PrefixBytes = Encoding.ASCII.GetBytes(Prefix);
        private static readonly byte[] _DigestPrefixBytes = Encoding.ASCII.GetBytes(DigestPrefix);

        private readonly FileHandleSecretHolder _Secret;

        private readonly object _DigestGate = new object();
        private Dictionary<string, NfsFileHandleTarget> _CurrentDigests = new Dictionary<string, NfsFileHandleTarget>(StringComparer.Ordinal);
        private Dictionary<string, NfsFileHandleTarget> _PreviousDigests = new Dictionary<string, NfsFileHandleTarget>(StringComparer.Ordinal);

        /// <summary>
        /// Gets a process-wide intrinsic filehandle provider instance with a random secret. A server configured without a
        /// filehandle provider does not use it: it makes its own provider with <see cref="OpenNfsServerSettings.FileHandleSecret"/>.
        /// </summary>
        public static IntrinsicHandleProvider Default { get; } = new IntrinsicHandleProvider();

        /// <summary>
        /// Initializes a new instance of the <see cref="IntrinsicHandleProvider"/> class with a random secret, so its
        /// handles are stale once the provider is gone (for example after a restart).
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
            _Secret = new FileHandleSecretHolder(CreateSecret());
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="IntrinsicHandleProvider"/> class that authenticates its handles with
        /// <paramref name="secret"/>. Providers with the same secret accept each other's inline handles, so servers that keep
        /// the secret (see <see cref="LoadOrCreateSecretFile"/>) keep their inline handles valid across restarts, and cluster
        /// nodes that share it accept each other's inline handles.
        /// </summary>
        /// <param name="secret">
        /// The secret. The provider keeps a copy.
        /// Minimum length: <see cref="MinimumSecretLengthBytes"/> bytes. Maximum length: <see cref="MaximumSecretLengthBytes"/> bytes.
        /// </param>
        /// <param name="maximumHandleLengthBytes">
        /// Maximum filehandle length in bytes, as for the other constructor.
        /// Default value: <c>1024</c>.
        /// Minimum value: <c>32</c>.
        /// Maximum value: <c>65535</c>.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="secret"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="secret"/> has an unsupported length.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumHandleLengthBytes"/> is outside the supported range.</exception>
        public IntrinsicHandleProvider(byte[] secret, int maximumHandleLengthBytes = 1024)
            : this(maximumHandleLengthBytes)
        {
            ArgumentNullException.ThrowIfNull(secret);
            ValidateSecret(secret, nameof(secret));
            _Secret = new FileHandleSecretHolder((byte[])secret.Clone());
        }

        internal IntrinsicHandleProvider(FileHandleSecretHolder secret)
            : this(1024)
        {
            ArgumentNullException.ThrowIfNull(secret);
            _Secret = secret;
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

        /// <summary>
        /// Creates a random secret of <see cref="GeneratedSecretLengthBytes"/> bytes from a cryptographic random number generator.
        /// </summary>
        /// <returns>The new secret.</returns>
        public static byte[] CreateSecret()
        {
            return RandomNumberGenerator.GetBytes(GeneratedSecretLengthBytes);
        }

        /// <summary>
        /// Reads the secret kept in <paramref name="path"/>, or, when the file does not exist, creates a random secret of
        /// <see cref="GeneratedSecretLengthBytes"/> bytes and writes it there first (to a temporary file that is flushed to
        /// disk and then moved into place; on Linux and macOS the file is readable and writable by its owner only). Keep
        /// the file with the server's other state, and give every node of a cluster the same file.
        /// </summary>
        /// <param name="path">Path of the secret file. Its directory is created when missing.</param>
        /// <returns>The secret.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null, empty, or whitespace.</exception>
        /// <exception cref="InvalidDataException">Thrown when the file exists but does not hold a secret of a supported length.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or written.</exception>
        public static byte[] LoadOrCreateSecretFile(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                string? directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                byte[] created = CreateSecret();
                string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    FileStreamOptions options = new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.None,
                    };
                    if (!OperatingSystem.IsWindows())
                    {
                        options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    }

                    using (FileStream stream = new FileStream(temporary, options))
                    {
                        stream.Write(created, 0, created.Length);
                        stream.Flush(flushToDisk: true);
                    }

                    try
                    {
                        // Another process may have created the file meanwhile; its secret wins.
                        File.Move(temporary, fullPath, overwrite: false);
                    }
                    catch (IOException) when (File.Exists(fullPath))
                    {
                    }
                }
                finally
                {
                    if (File.Exists(temporary))
                    {
                        File.Delete(temporary);
                    }
                }
            }

            byte[] secret = File.ReadAllBytes(fullPath);
            if (secret.Length < MinimumSecretLengthBytes || secret.Length > MaximumSecretLengthBytes)
            {
                throw new InvalidDataException(
                    "The filehandle secret file '" + fullPath + "' holds " + secret.Length + " bytes; a secret must hold between "
                    + MinimumSecretLengthBytes + " and " + MaximumSecretLengthBytes + " bytes.");
            }

            return secret;
        }

        internal static void ValidateSecret(ReadOnlySpan<byte> secret, string parameterName)
        {
            if (secret.Length < MinimumSecretLengthBytes || secret.Length > MaximumSecretLengthBytes)
            {
                throw new ArgumentException(
                    "A filehandle secret must hold between " + MinimumSecretLengthBytes + " and " + MaximumSecretLengthBytes + " bytes; got " + secret.Length + ".",
                    parameterName);
            }
        }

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
            byte[] secret = _Secret.Secret;

            if (payloadBytes.Length + AuthenticatorLengthBytes <= Math.Min(InlineHandleLimitBytes, MaximumHandleLengthBytes))
            {
                byte[] inline = new byte[payloadBytes.Length + AuthenticatorLengthBytes];
                Buffer.BlockCopy(payloadBytes, 0, inline, 0, payloadBytes.Length);
                byte[] mac = ComputeMac(secret, InlineDomain, payloadBytes);
                Buffer.BlockCopy(mac, 0, inline, payloadBytes.Length, AuthenticatorLengthBytes);
                return Task.FromResult(new NfsCreateFileHandleResponse(new NfsFileHandle(inline)));
            }

            if (DigestHandleLengthBytes > MaximumHandleLengthBytes)
            {
                throw new InvalidOperationException(
                    "The intrinsic filehandle for export path '" + target.ExportPath + "' and source path '" + target.SourcePath + "' exceeded the configured maximum length of " + MaximumHandleLengthBytes + " bytes.");
            }

            byte[] digest = ComputeMac(secret, DigestDomain, payloadBytes);
            byte[] handleBytes = new byte[DigestHandleLengthBytes];
            Buffer.BlockCopy(_DigestPrefixBytes, 0, handleBytes, 0, _DigestPrefixBytes.Length);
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
                && handleBytes.Slice(0, _DigestPrefixBytes.Length).SequenceEqual(_DigestPrefixBytes))
            {
                // The key is the HMAC of a target this provider recorded, so only handles it issued are found.
                string digestKey = Convert.ToHexString(handleBytes.Slice(DigestPrefix.Length));
                NfsFileHandleTarget? digestTarget = FindDigest(digestKey);
                return Task.FromResult(new NfsResolveFileHandleResponse(
                    digestTarget is not null
                        ? new NfsFileHandleResolution(found: true, target: digestTarget)
                        : new NfsFileHandleResolution(found: false)));
            }

            // An inline handle is the encoded target and its truncated HMAC; one that does not verify was not issued under
            // this secret (it is forged, or it predates a secret change) and names nothing.
            if (handleBytes.Length <= _PrefixBytes.Length + AuthenticatorLengthBytes
                || handleBytes.Length > InlineHandleLimitBytes
                || !handleBytes.Slice(0, _PrefixBytes.Length).SequenceEqual(_PrefixBytes))
            {
                // Bytes of a length or prefix this provider never writes fail its consistency checks: malformed, not stale
                // (RFC 7530 4.2.3, RFC 8881 15.1.2.1 NFS4ERR_BADHANDLE).
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false) { IsMalformed = true }));
            }

            ReadOnlySpan<byte> payloadBytes = handleBytes.Slice(0, handleBytes.Length - AuthenticatorLengthBytes);
            byte[] expectedMac = ComputeMac(_Secret.Secret, InlineDomain, payloadBytes);
            if (!CryptographicOperations.FixedTimeEquals(
                expectedMac.AsSpan(0, AuthenticatorLengthBytes),
                handleBytes.Slice(payloadBytes.Length, AuthenticatorLengthBytes)))
            {
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false)));
            }

            string payload = Encoding.UTF8.GetString(payloadBytes);
            string[] components = payload.Split('\0');

            if (components.Length != 5 || !string.Equals(components[0], Prefix, StringComparison.Ordinal))
            {
                // Not a path handle or a digest handle of this provider: malformed, not stale.
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false) { IsMalformed = true }));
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

        private static byte[] ComputeMac(byte[] secret, byte domain, ReadOnlySpan<byte> payload)
        {
            byte[] input = new byte[payload.Length + 1];
            input[0] = domain;
            payload.CopyTo(input.AsSpan(1));
            return HMACSHA256.HashData(secret, input);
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
