namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Optional host contract for creating special files: named pipes, sockets and character and block devices
    /// (NFSv4 <c>CREATE</c> of <c>NF4FIFO</c>, <c>NF4SOCK</c>, <c>NF4CHR</c> and <c>NF4BLK</c>).
    /// </summary>
    /// <remarks>
    /// A file system that does not implement this interface makes the NFSv4.0 server answer such a <c>CREATE</c> with
    /// <c>NFS4ERR_BADTYPE</c> (RFC 7530 16.4.4). Objects the host reports with <see cref="NfsPathInfo.SpecialFileKind"/> are
    /// served whether or not the host can create them.
    /// </remarks>
    public interface INfsSpecialFiles
    {
        /// <summary>
        /// Creates a special file beneath a directory.
        /// </summary>
        /// <param name="request">The create request.</param>
        /// <returns>
        /// The create result. When the entry already exists the host returns its path information with
        /// <see cref="NfsCreatePathResponse.CreatedNew"/> set to <c>false</c> and leaves it unchanged.
        /// </returns>
        /// <exception cref="System.NotSupportedException">
        /// The host cannot create this kind of special file, for example a device without the privilege to do so. The
        /// NFSv4.0 server answers <c>NFS4ERR_BADTYPE</c>.
        /// </exception>
        Task<NfsCreatePathResponse> CreateSpecialFileAsync(NfsCreateSpecialFileRequest request);
    }
}
