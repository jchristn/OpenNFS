namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for resolving a server-side filehandle.
    /// </summary>
    public sealed class NfsResolveFileHandleRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsResolveFileHandleRequest"/> class.
        /// </summary>
        /// <param name="fileHandle">Filehandle to resolve.</param>
        /// <param name="cancellationToken">Cancellation token for the filehandle-resolution operation.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileHandle"/> is null.</exception>
        public NfsResolveFileHandleRequest(NfsFileHandle fileHandle, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(fileHandle);
            FileHandle = fileHandle;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsResolveFileHandleRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="fileHandle">Filehandle to resolve.</param>
        /// <param name="cancellationToken">Cancellation token for the filehandle-resolution operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileHandle"/> is null.</exception>
        public NfsResolveFileHandleRequest(
            NfsFileHandle fileHandle,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(fileHandle, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the filehandle to resolve.
        /// </summary>
        public NfsFileHandle FileHandle { get; }

        /// <summary>
        /// Gets the cancellation token for the filehandle-resolution operation.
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
