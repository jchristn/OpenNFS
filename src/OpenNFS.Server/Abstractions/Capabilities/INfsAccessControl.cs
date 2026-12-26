namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Lets a host decide what ACCESS reports and which NFSv4 OPENs succeed. Implement it on the class that implements
    /// <see cref="INfsFileSystem"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without it, ACCESS grants every right that fits the kind of object and OPEN is not checked: a caller learns that a file
    /// is off limits from the first READ or WRITE, which the host refuses. NFSv3 has no OPEN; its clients rely on ACCESS.
    /// </para>
    /// <para>
    /// The server asks before an OPEN of an existing file takes effect. It does not ask about a file the OPEN itself creates:
    /// whoever creates a file may write to it whatever its mode says (RFC 7530 Section 16.16.5). A read-only export takes away the
    /// modifying rights whatever the host answers.
    /// </para>
    /// <para>
    /// POSIX expectations of clients: the owner of a file may open it for what its mode denies, because the client has
    /// checked the mode and may have opened the file before the mode changed; and a program is executed by opening it for
    /// reading, so an OPEN for <see cref="NfsAccessRights.Read"/> should succeed for a caller who may only execute the file.
    /// </para>
    /// <para>
    /// A refused OPEN is answered with NFS4ERR_ACCESS. Throw <see cref="NfsNotPermittedException"/> for NFS4ERR_PERM, or
    /// <see cref="NfsTryAgainLaterException"/> for NFS4ERR_DELAY and NFS3ERR_JUKEBOX. Implementations must be thread safe.
    /// </para>
    /// </remarks>
    public interface INfsAccessControl
    {
        /// <summary>
        /// Returns the rights the caller has on an object.
        /// </summary>
        /// <param name="request">The object, the rights asked for, and the caller.</param>
        /// <returns>The granted rights.</returns>
        Task<NfsCheckAccessResponse> CheckAccessAsync(NfsCheckAccessRequest request);
    }
}
