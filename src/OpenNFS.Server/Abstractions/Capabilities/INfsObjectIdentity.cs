namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Optional host contract that declares the file system's source identifiers opaque: stable object identifiers
    /// (for example database keys) rather than filesystem paths. Implement it on the configured <see cref="INfsFileSystem"/>;
    /// the server discovers it automatically.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When the file system implements this interface the server never splits, combines, normalizes, or compares source
    /// identifiers as paths. It obtains child identifiers only from <c>LookupPathAsync</c>, <c>CreatePathAsync</c>,
    /// directory reads and similar responses (<see cref="NfsPathInfo.Path"/>), parents only from <see cref="GetParentAsync"/>,
    /// export membership only from <see cref="CheckExportMembershipAsync"/>, and compares identifiers only for ordinal equality.
    /// NFSv4 open, lock, and delegation state is keyed by the object's stable identity (<see cref="NfsPathInfo.Identity"/>,
    /// falling back to <see cref="NfsFileHandleTarget.StableIdentity"/>, then to the source identifier itself), so it survives
    /// renames of the object and of its ancestors.
    /// </para>
    /// <para>
    /// A host that opts in must keep each object's source identifier unchanged for the object's lifetime, including across
    /// renames, so filehandles minted for it stay valid (no <c>NFS3ERR_STALE</c> / <c>NFS4ERR_STALE</c> after a rename).
    /// It must also keep an object readable and writable through its source identifier while the server holds a reference
    /// to it (between <see cref="RetainObjectAsync"/> and <see cref="ReleaseObjectAsync"/>), even after its last name was
    /// removed, so a file unlinked while open stays usable until it is closed (RFC 7530 section 9).
    /// </para>
    /// <para>
    /// Hosts that do not implement this interface keep the path behavior: source identifiers are treated as paths.
    /// </para>
    /// </remarks>
    public interface INfsObjectIdentity
    {
        /// <summary>
        /// Resolves the parent directory of an object within an export. Used for NFSv4 <c>LOOKUPP</c>, NFSv3 <c>LOOKUP ".."</c>,
        /// and the check that refuses to move a directory beneath itself.
        /// </summary>
        /// <param name="request">Request context naming the export and the object.</param>
        /// <returns>The parent directory, or a response with no parent when the object is the export root.</returns>
        Task<NfsGetParentResponse> GetParentAsync(NfsGetParentRequest request);

        /// <summary>
        /// Reports whether an object is the root of an export or lies beneath it.
        /// </summary>
        /// <param name="request">Request context naming the export and the object.</param>
        /// <returns>The membership decision.</returns>
        Task<NfsCheckExportMembershipResponse> CheckExportMembershipAsync(NfsCheckExportMembershipRequest request);

        /// <summary>
        /// Notifies the host that the server now holds NFSv4 open state on an object. The server calls this once per object
        /// when the first open of it is granted; the host must keep the object alive until the matching
        /// <see cref="ReleaseObjectAsync"/>, even when its last directory entry is removed.
        /// </summary>
        /// <param name="request">Request context naming the object.</param>
        /// <returns>An acknowledgement.</returns>
        Task<NfsObjectReferenceResponse> RetainObjectAsync(NfsObjectReferenceRequest request);

        /// <summary>
        /// Notifies the host that the server no longer holds NFSv4 open state on an object: the last open was closed or its
        /// client's lease expired. A host may then reclaim an object that has no remaining directory entries.
        /// </summary>
        /// <param name="request">Request context naming the object.</param>
        /// <returns>An acknowledgement.</returns>
        Task<NfsObjectReferenceResponse> ReleaseObjectAsync(NfsObjectReferenceRequest request);
    }
}
