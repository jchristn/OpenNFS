namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for resolving information about a host-local source path.
    /// </summary>
    public sealed class NfsGetPathInfoRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetPathInfoRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host-local source path to resolve.</param>
        /// <param name="cancellationToken">Cancellation token for the path-resolution operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsGetPathInfoRequest(string sourcePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The path-info request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetPathInfoRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="sourcePath">Host-local source path to resolve.</param>
        /// <param name="cancellationToken">Cancellation token for the path-resolution operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsGetPathInfoRequest(
            string sourcePath,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(sourcePath, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path to resolve.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the cancellation token for the path-resolution operation.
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
