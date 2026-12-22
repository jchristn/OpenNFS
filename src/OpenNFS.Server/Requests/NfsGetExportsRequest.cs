namespace OpenNFS.Server.Requests
{
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for resolving the exports exposed by the configured host.
    /// </summary>
    public sealed class NfsGetExportsRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetExportsRequest"/> class.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token for the export-resolution operation.</param>
        public NfsGetExportsRequest(CancellationToken cancellationToken = default)
        {
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetExportsRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token for the export-resolution operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        public NfsGetExportsRequest(
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the cancellation token for the export-resolution operation.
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
