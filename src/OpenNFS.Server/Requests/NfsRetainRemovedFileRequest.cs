namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;

    /// <summary>
    /// A file the server is about to remove or replace while clients hold it open, passed to
    /// <see cref="Abstractions.Capabilities.INfsRemovedFileRetention.RetainRemovedFileAsync"/>.
    /// </summary>
    public sealed class NfsRetainRemovedFileRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsRetainRemovedFileRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host source path of the file, which still exists.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is null, empty, or whitespace.</exception>
        public NfsRetainRemovedFileRequest(string sourcePath, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            SourcePath = sourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the host source path of the file.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }
    }
}
