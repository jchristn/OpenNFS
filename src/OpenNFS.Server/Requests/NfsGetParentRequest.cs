namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for resolving the parent directory of an object whose source identifier is opaque
    /// (see <c>INfsObjectIdentity.GetParentAsync</c>).
    /// </summary>
    public sealed class NfsGetParentRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetParentRequest"/> class.
        /// </summary>
        /// <param name="exportPath">Client-visible export path the object was reached through. Must begin with <c>/</c>.</param>
        /// <param name="exportSourcePath">Source identifier of the export root directory.</param>
        /// <param name="sourcePath">Source identifier of the object whose parent is requested.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <exception cref="ArgumentException">Thrown when a value is null, empty, or whitespace, or <paramref name="exportPath"/> does not begin with <c>/</c>.</exception>
        public NfsGetParentRequest(
            string exportPath,
            string exportSourcePath,
            string sourcePath,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(exportSourcePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            if (!exportPath.StartsWith("/", StringComparison.Ordinal))
            {
                throw new ArgumentException("The export path must start with '/'.", nameof(exportPath));
            }

            ExportPath = exportPath;
            ExportSourcePath = exportSourcePath;
            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetParentRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="exportPath">Client-visible export path the object was reached through. Must begin with <c>/</c>.</param>
        /// <param name="exportSourcePath">Source identifier of the export root directory.</param>
        /// <param name="sourcePath">Source identifier of the object whose parent is requested.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when a value is null, empty, or whitespace, or <paramref name="exportPath"/> does not begin with <c>/</c>.</exception>
        public NfsGetParentRequest(
            string exportPath,
            string exportSourcePath,
            string sourcePath,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(exportPath, exportSourcePath, sourcePath, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the client-visible export path the object was reached through.
        /// </summary>
        public string ExportPath { get; }

        /// <summary>
        /// Gets the source identifier of the export root directory.
        /// </summary>
        public string ExportSourcePath { get; }

        /// <summary>
        /// Gets the source identifier of the object whose parent is requested.
        /// </summary>
        public string SourcePath { get; }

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
