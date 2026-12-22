namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Optional capability of a path-based <see cref="INfsFileSystem"/>: keeps a regular file that clients still hold
    /// open reachable after the server removes it or replaces it by a rename. A file a client holds open continues to
    /// exist until its last open is closed, and a server must not make the filehandle of an object that still exists
    /// stale (RFC 7530 sections 4.2.3 and 16.16, RFC 8881 sections 4.2.3 and 18.25).
    /// </summary>
    /// <remarks>
    /// Before it removes or replaces a file that has NFSv4.x open state or a byte-range lock, the server calls
    /// <see cref="RetainRemovedFileAsync"/>. The host keeps the file's data reachable (for example through an open file
    /// descriptor) under the returned retained source path, which names no entry of the namespace. The server then
    /// moves the file's handles and state to that path and performs the removal or rename. Every
    /// <see cref="INfsFileSystem"/> and <see cref="INfsAttributeMutation"/> call for the retained path acts on the
    /// retained file. Once no open state or lock refers to it, the server calls <see cref="ReleaseRemovedFileAsync"/> and
    /// the retained file's handles become stale. The server does not use this capability with a file system that
    /// implements <see cref="INfsObjectIdentity"/>, nor with a filehandle provider that does not implement
    /// <see cref="IFileHandleLifecycle"/>, because such handles cannot follow the file to its retained path.
    /// </remarks>
    public interface INfsRemovedFileRetention
    {
        /// <summary>
        /// Starts keeping a regular file reachable before the server removes or replaces it.
        /// </summary>
        /// <param name="request">The file to keep.</param>
        /// <returns>The retained source path, or a response without one when the host cannot keep the file.</returns>
        Task<NfsRetainRemovedFileResponse> RetainRemovedFileAsync(NfsRetainRemovedFileRequest request);

        /// <summary>
        /// Stops keeping a retained file. The host releases what it kept, and the file's storage is freed when no other
        /// name refers to it.
        /// </summary>
        /// <param name="request">The retained file to release.</param>
        /// <returns>A task that completes when the file is released.</returns>
        Task ReleaseRemovedFileAsync(NfsReleaseRemovedFileRequest request);
    }
}
