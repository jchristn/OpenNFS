namespace OpenNFS.Server.Responses
{
    using System;

    /// <summary>
    /// The result of <see cref="Abstractions.Capabilities.INfsRemovedFileRetention.RetainRemovedFileAsync"/>.
    /// </summary>
    public sealed class NfsRetainRemovedFileResponse
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsRetainRemovedFileResponse"/> class for a host that could not
        /// keep the file. The server then removes or replaces it at once, as without the capability.
        /// </summary>
        public NfsRetainRemovedFileResponse()
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsRetainRemovedFileResponse"/> class for a kept file.
        /// </summary>
        /// <param name="retainedSourcePath">
        /// The source path the file stays reachable under until it is released. It must name no entry of the namespace
        /// and must not be returned for another file while this one is retained.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="retainedSourcePath"/> is null, empty, or whitespace.</exception>
        public NfsRetainRemovedFileResponse(string retainedSourcePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(retainedSourcePath);
            RetainedSourcePath = retainedSourcePath;
        }

        /// <summary>
        /// Gets the retained source path, or null when the host could not keep the file.
        /// </summary>
        public string? RetainedSourcePath { get; }
    }
}
