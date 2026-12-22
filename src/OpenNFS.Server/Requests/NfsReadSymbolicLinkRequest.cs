namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for reading a symbolic-link target from a host-local path.
    /// </summary>
    public sealed class NfsReadSymbolicLinkRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadSymbolicLinkRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the symbolic link.</param>
        /// <param name="cancellationToken">Cancellation token for the symbolic-link-read operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsReadSymbolicLinkRequest(string sourcePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The read-symbolic-link request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadSymbolicLinkRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the symbolic link.</param>
        /// <param name="cancellationToken">Cancellation token for the symbolic-link-read operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsReadSymbolicLinkRequest(
            string sourcePath,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(sourcePath, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path for the symbolic link.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the cancellation token for the symbolic-link-read operation.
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
