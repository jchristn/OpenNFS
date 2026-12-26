namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Lets a host say how large its storage is and how much of it is free. Implement it on the class that implements
    /// <see cref="INfsFileSystem"/>.
    /// </summary>
    /// <remarks>
    /// NFSv3 <c>FSSTAT</c> (RFC 1813 Section 3.3.18) and the NFSv4 attributes <c>space_avail</c>, <c>space_free</c>,
    /// <c>space_total</c>, <c>files_avail</c>, <c>files_free</c> and <c>files_total</c> (RFC 7530 Section 5.8.2) report the answer;
    /// <c>df</c> shows it. Without this contract <c>FSSTAT</c> reports 0, and NFSv4 reports the local volume of a path-based host
    /// and 0 for a host with opaque identifiers. Implementations must be thread safe, and quick: clients ask often.
    /// </remarks>
    public interface INfsSpaceInformation
    {
        /// <summary>
        /// Returns the size and the free space of the storage behind an object.
        /// </summary>
        /// <param name="request">The object and the caller.</param>
        /// <returns>The size and the free space, as they apply to the caller.</returns>
        Task<NfsGetSpaceResponse> GetSpaceAsync(NfsGetSpaceRequest request);
    }
}
