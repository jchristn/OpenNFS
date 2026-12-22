namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context telling a host that the server started or stopped holding NFSv4 open state on an object
    /// (see <c>INfsObjectIdentity.RetainObjectAsync</c> and <c>INfsObjectIdentity.ReleaseObjectAsync</c>).
    /// </summary>
    public sealed class NfsObjectReferenceRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsObjectReferenceRequest"/> class.
        /// </summary>
        /// <param name="exportPath">Client-visible export path the object was opened through. Must begin with <c>/</c>.</param>
        /// <param name="sourcePath">Source identifier of the object.</param>
        /// <param name="identity">Stable identity of the object that the server keys its open state by.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace, or <paramref name="exportPath"/> does not begin with <c>/</c>.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="identity"/> is null.</exception>
        public NfsObjectReferenceRequest(
            string exportPath,
            string sourcePath,
            NfsFileHandleIdentity identity,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentNullException.ThrowIfNull(identity);
            if (!exportPath.StartsWith("/", StringComparison.Ordinal))
            {
                throw new ArgumentException("The export path must start with '/'.", nameof(exportPath));
            }

            ExportPath = exportPath;
            SourcePath = sourcePath;
            Identity = identity;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsObjectReferenceRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="exportPath">Client-visible export path the object was opened through. Must begin with <c>/</c>.</param>
        /// <param name="sourcePath">Source identifier of the object.</param>
        /// <param name="identity">Stable identity of the object that the server keys its open state by.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace, or <paramref name="exportPath"/> does not begin with <c>/</c>.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="identity"/> is null.</exception>
        public NfsObjectReferenceRequest(
            string exportPath,
            string sourcePath,
            NfsFileHandleIdentity identity,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(exportPath, sourcePath, identity, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the client-visible export path the object was opened through.
        /// </summary>
        public string ExportPath { get; }

        /// <summary>
        /// Gets the source identifier of the object.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the stable identity of the object that the server keys its open state by.
        /// </summary>
        public NfsFileHandleIdentity Identity { get; }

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
