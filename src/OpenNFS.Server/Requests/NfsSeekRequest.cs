namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for finding the next data or hole boundary in a sparse file, mirroring the RFC 7862
    /// <c>SEEK</c> operation.
    /// </summary>
    public sealed class NfsSeekRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsSeekRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the file to seek within.</param>
        /// <param name="offset">Zero-based byte offset at which to start the search.</param>
        /// <param name="searchForData"><c>true</c> to find the next data extent; <c>false</c> to find the next hole.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        public NfsSeekRequest(
            string sourcePath,
            ulong offset,
            bool searchForData,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The seek request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            Offset = offset;
            SearchForData = searchForData;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsSeekRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the file to seek within.</param>
        /// <param name="offset">Zero-based byte offset at which to start the search.</param>
        /// <param name="searchForData"><c>true</c> to find the next data extent; <c>false</c> to find the next hole.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        public NfsSeekRequest(
            string sourcePath,
            ulong offset,
            bool searchForData,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(sourcePath, offset, searchForData, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path for the file to seek within.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the zero-based byte offset at which to start the search.
        /// </summary>
        public ulong Offset { get; }

        /// <summary>
        /// Gets a value indicating whether to find the next data extent (<c>true</c>) or the next hole (<c>false</c>).
        /// </summary>
        public bool SearchForData { get; }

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
