namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for enumerating child entries beneath a host-local directory path.
    /// </summary>
    public sealed class NfsReadDirectoryRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadDirectoryRequest"/> class.
        /// </summary>
        /// <param name="directorySourcePath">Host-local source path for the directory to enumerate.</param>
        /// <param name="cancellationToken">Cancellation token for the directory-read operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="directorySourcePath"/> is empty or whitespace.</exception>
        public NfsReadDirectoryRequest(string directorySourcePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(directorySourcePath))
            {
                throw new ArgumentException("The read-directory request must contain a non-empty directory source path.", nameof(directorySourcePath));
            }

            DirectorySourcePath = directorySourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadDirectoryRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="directorySourcePath">Host-local source path for the directory to enumerate.</param>
        /// <param name="cancellationToken">Cancellation token for the directory-read operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="directorySourcePath"/> is empty or whitespace.</exception>
        public NfsReadDirectoryRequest(
            string directorySourcePath,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(directorySourcePath, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path for the directory to enumerate.
        /// </summary>
        public string DirectorySourcePath { get; }

        /// <summary>
        /// Gets the cancellation token for the directory-read operation.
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
