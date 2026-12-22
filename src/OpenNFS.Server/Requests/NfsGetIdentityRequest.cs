namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for resolving owner and group identity strings for a host-local path.
    /// </summary>
    public sealed class NfsGetIdentityRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetIdentityRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host-local source path whose owner and group strings are being resolved.</param>
        /// <param name="pathKind">Best-known kind for the target path.</param>
        /// <param name="cancellationToken">Cancellation token for the identity-mapping operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsGetIdentityRequest(
            string sourcePath,
            NfsPathKind pathKind,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The identity-mapping request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            PathKind = pathKind;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetIdentityRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="sourcePath">Host-local source path whose owner and group strings are being resolved.</param>
        /// <param name="pathKind">Best-known kind for the target path.</param>
        /// <param name="cancellationToken">Cancellation token for the identity-mapping operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty or whitespace.</exception>
        public NfsGetIdentityRequest(
            string sourcePath,
            NfsPathKind pathKind,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(sourcePath, pathKind, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path whose owner and group strings are being resolved.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the best-known kind for the target path.
        /// </summary>
        public NfsPathKind PathKind { get; }

        /// <summary>
        /// Gets the cancellation token for the identity-mapping operation.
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
