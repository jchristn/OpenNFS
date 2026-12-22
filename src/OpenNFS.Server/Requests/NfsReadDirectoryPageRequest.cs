namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for reading one page of a directory (see <c>INfsDirectoryPaging.ReadDirectoryPageAsync</c>).
    /// The cookie and verifier are the values the client sent in NFSv3 <c>READDIR</c> / <c>READDIRPLUS</c> (RFC 1813 3.3.16, 3.3.17)
    /// or NFSv4 <c>READDIR</c> (RFC 7530 16.24), passed through unchanged.
    /// </summary>
    public sealed class NfsReadDirectoryPageRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadDirectoryPageRequest"/> class.
        /// </summary>
        /// <param name="directorySourcePath">Source identifier of the directory to read.</param>
        /// <param name="cookie">
        /// Position to resume after: <c>0</c> to start at the beginning, otherwise the cookie of the last entry the client received.
        /// </param>
        /// <param name="cookieVerifier">
        /// Verifier the client received with <paramref name="cookie"/>, as a big-endian 64-bit value; <c>0</c> when
        /// <paramref name="cookie"/> is <c>0</c>.
        /// </param>
        /// <param name="maximumEntryCount">
        /// Upper bound on entries the server can place in the reply, derived from the client's byte limit.
        /// The host may return fewer. Minimum value: <c>1</c>.
        /// </param>
        /// <param name="byteCountHint">
        /// The client's byte limit for the reply (<c>count</c> or <c>maxcount</c>), for hosts that size pages by bytes.
        /// </param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="directorySourcePath"/> is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumEntryCount"/> is less than 1.</exception>
        public NfsReadDirectoryPageRequest(
            string directorySourcePath,
            ulong cookie,
            ulong cookieVerifier,
            int maximumEntryCount,
            uint byteCountHint,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directorySourcePath);
            if (maximumEntryCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumEntryCount), maximumEntryCount, "The maximum entry count must be at least 1.");
            }

            DirectorySourcePath = directorySourcePath;
            Cookie = cookie;
            CookieVerifier = cookieVerifier;
            MaximumEntryCount = maximumEntryCount;
            ByteCountHint = byteCountHint;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadDirectoryPageRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="directorySourcePath">Source identifier of the directory to read.</param>
        /// <param name="cookie">
        /// Position to resume after: <c>0</c> to start at the beginning, otherwise the cookie of the last entry the client received.
        /// </param>
        /// <param name="cookieVerifier">
        /// Verifier the client received with <paramref name="cookie"/>, as a big-endian 64-bit value; <c>0</c> when
        /// <paramref name="cookie"/> is <c>0</c>.
        /// </param>
        /// <param name="maximumEntryCount">
        /// Upper bound on entries the server can place in the reply, derived from the client's byte limit.
        /// The host may return fewer. Minimum value: <c>1</c>.
        /// </param>
        /// <param name="byteCountHint">
        /// The client's byte limit for the reply (<c>count</c> or <c>maxcount</c>), for hosts that size pages by bytes.
        /// </param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="directorySourcePath"/> is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumEntryCount"/> is less than 1.</exception>
        public NfsReadDirectoryPageRequest(
            string directorySourcePath,
            ulong cookie,
            ulong cookieVerifier,
            int maximumEntryCount,
            uint byteCountHint,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(directorySourcePath, cookie, cookieVerifier, maximumEntryCount, byteCountHint, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the source identifier of the directory to read.
        /// </summary>
        public string DirectorySourcePath { get; }

        /// <summary>
        /// Gets the position to resume after; <c>0</c> means the beginning of the directory.
        /// </summary>
        public ulong Cookie { get; }

        /// <summary>
        /// Gets the verifier the client received with <see cref="Cookie"/>; <c>0</c> on the first read.
        /// </summary>
        public ulong CookieVerifier { get; }

        /// <summary>
        /// Gets the upper bound on entries the server can place in the reply. The host may return fewer.
        /// </summary>
        public int MaximumEntryCount { get; }

        /// <summary>
        /// Gets the client's byte limit for the reply.
        /// </summary>
        public uint ByteCountHint { get; }

        /// <summary>
        /// Gets the cancellation token for the operation.
        /// </summary>
        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Gets the identity and transport context of the protocol caller that caused this request.
        /// The value is <c>null</c> when the request does not originate from a protocol call, or when the protocol
        /// path that issued it does not supply caller information.
        /// </summary>
        public NfsCallerContext? Caller { get; private set; }

        void INfsCallerBearingRequest.AttachCaller(NfsCallerContext caller)
        {
            Caller ??= caller;
        }
    }
}
