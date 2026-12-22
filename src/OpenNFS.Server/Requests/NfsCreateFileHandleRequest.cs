namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for creating or reusing a stable server-side filehandle.
    /// </summary>
    public sealed class NfsCreateFileHandleRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsCreateFileHandleRequest"/> class.
        /// </summary>
        /// <param name="target">Host-visible target that the filehandle should represent.</param>
        /// <param name="cancellationToken">Cancellation token for the filehandle-creation operation.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        public NfsCreateFileHandleRequest(NfsFileHandleTarget target, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(target);
            Target = target;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsCreateFileHandleRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="target">Host-visible target that the filehandle should represent.</param>
        /// <param name="cancellationToken">Cancellation token for the filehandle-creation operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        public NfsCreateFileHandleRequest(
            NfsFileHandleTarget target,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(target, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the target that the filehandle should represent.
        /// </summary>
        public NfsFileHandleTarget Target { get; }

        /// <summary>
        /// Gets the cancellation token for the filehandle-creation operation.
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
