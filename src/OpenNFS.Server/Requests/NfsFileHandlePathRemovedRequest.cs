namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;

    /// <summary>
    /// A removal the host completed through the server, passed to <see cref="Abstractions.IFileHandleLifecycle.PathRemovedAsync"/>.
    /// </summary>
    public sealed class NfsFileHandlePathRemovedRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsFileHandlePathRemovedRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host source path of the removed object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is null, empty, or whitespace.</exception>
        public NfsFileHandlePathRemovedRequest(string sourcePath, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the host source path of the removed object.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }
    }
}
