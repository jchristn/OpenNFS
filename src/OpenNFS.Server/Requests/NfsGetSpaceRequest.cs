namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Asks for the size and the free space of the storage behind an object.
    /// </summary>
    public sealed class NfsGetSpaceRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Creates the request.
        /// </summary>
        /// <param name="exportPath">The export the client reached the object through.</param>
        /// <param name="sourcePath">The host source path, or the opaque source identifier, of the object. Must not be empty.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="exportPath"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty.</exception>
        public NfsGetSpaceRequest(string exportPath, string sourcePath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(exportPath);
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The get-space request must contain a non-empty source path.", nameof(sourcePath));
            }

            ExportPath = exportPath;
            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the export the client reached the object through.
        /// </summary>
        public string ExportPath { get; }

        /// <summary>
        /// Gets the host source path, or the opaque source identifier, of the object: usually the root of a mount.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Gets the identity and transport context of the protocol caller that caused this request, or null when the request
        /// does not originate from a protocol call.
        /// </summary>
        public NfsCallerContext? Caller { get; private set; }

        void INfsCallerBearingRequest.AttachCaller(NfsCallerContext caller)
        {
            Caller ??= caller;
        }
    }
}
