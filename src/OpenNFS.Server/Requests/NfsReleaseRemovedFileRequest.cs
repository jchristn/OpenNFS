namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;

    /// <summary>
    /// A retained file no open state or lock refers to any more, passed to
    /// <see cref="Abstractions.Capabilities.INfsRemovedFileRetention.ReleaseRemovedFileAsync"/>.
    /// </summary>
    public sealed class NfsReleaseRemovedFileRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReleaseRemovedFileRequest"/> class.
        /// </summary>
        /// <param name="retainedSourcePath">The retained source path the host returned for the file.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="retainedSourcePath"/> is null, empty, or whitespace.</exception>
        public NfsReleaseRemovedFileRequest(string retainedSourcePath, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(retainedSourcePath);
            RetainedSourcePath = retainedSourcePath;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the retained source path.
        /// </summary>
        public string RetainedSourcePath { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }
    }
}
