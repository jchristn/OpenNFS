namespace OpenNFS.Server.Abstractions
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;

    /// <summary>
    /// Optional companion of <see cref="IFileHandleProvider"/>: tells the server whether the provider's filehandles are
    /// persistent, and tells the provider about renames and removals made through the server, so a persistent handle
    /// keeps naming the same object for the object's lifetime (RFC 7530 section 4.2.2, RFC 8881 section 4.2.2). A
    /// provider that does not implement it is treated as persistent and is told nothing. With a file system that
    /// implements <see cref="Capabilities.INfsObjectIdentity"/> the provider is not told about renames and removals: its source
    /// identifiers are opaque and already name the object rather than a path.
    /// </summary>
    public interface IFileHandleLifecycle
    {
        /// <summary>
        /// Gets a value indicating whether every handle the provider issues names one object for that object's lifetime,
        /// across server restarts and renames. NFSv4 servers report <c>FH4_PERSISTENT</c> in <c>fh_expire_type</c> when
        /// this is true and <c>FH4_VOLATILE_ANY</c> when it is false (RFC 7530 section 4.2.3, RFC 8881 section 4.2.3).
        /// </summary>
        bool HandlesArePersistent { get; }

        /// <summary>
        /// Called after the host renamed an object through the server. Handles of the renamed object, and of everything
        /// under it when it is a directory, keep naming it at its new path; handles of an object the rename replaced
        /// become stale. Also called before a removal or a replacing rename of a file clients still hold open, to move
        /// the file's handles to the retained path its file system keeps it under (see
        /// <see cref="Capabilities.INfsRemovedFileRetention"/>); that path is removed once the last open is closed.
        /// </summary>
        /// <param name="request">The rename that took place.</param>
        /// <returns>A task that completes when the provider has recorded the rename durably.</returns>
        Task PathRenamedAsync(NfsFileHandlePathRenamedRequest request);

        /// <summary>
        /// Called after the host removed an object through the server. Handles of the object become stale and are never
        /// issued for another object.
        /// </summary>
        /// <param name="request">The removal that took place.</param>
        /// <returns>A task that completes when the provider has recorded the removal durably.</returns>
        Task PathRemovedAsync(NfsFileHandlePathRemovedRequest request);
    }
}
