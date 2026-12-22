namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;

    /// <summary>
    /// A rename the host completed through the server, passed to <see cref="Abstractions.IFileHandleLifecycle.PathRenamedAsync"/>.
    /// </summary>
    public sealed class NfsFileHandlePathRenamedRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsFileHandlePathRenamedRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host source path the object had before the rename.</param>
        /// <param name="destinationPath">Host source path the object has after the rename.</param>
        /// <param name="replacedDestination">Whether the rename replaced an object that existed at the destination.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <exception cref="ArgumentException">Thrown when a path is null, empty, or whitespace.</exception>
        public NfsFileHandlePathRenamedRequest(string sourcePath, string destinationPath, bool replacedDestination, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
            SourcePath = sourcePath;
            DestinationPath = destinationPath;
            ReplacedDestination = replacedDestination;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the host source path the object had before the rename.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the host source path the object has after the rename.
        /// </summary>
        public string DestinationPath { get; }

        /// <summary>
        /// Gets a value indicating whether the rename replaced an object that existed at the destination.
        /// </summary>
        public bool ReplacedDestination { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }
    }
}
