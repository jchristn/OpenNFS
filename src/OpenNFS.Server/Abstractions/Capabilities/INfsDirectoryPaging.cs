namespace OpenNFS.Server.Abstractions.Capabilities
{
    using System.Threading.Tasks;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Optional host contract for reading directories one page at a time with host-defined cookies, instead of returning a
    /// whole directory from <c>INfsFileSystem.ReadDirectoryAsync</c>. Implement it on the configured <see cref="INfsFileSystem"/>;
    /// the server discovers it automatically and uses it for NFSv3 <c>READDIR</c> and <c>READDIRPLUS</c> (RFC 1813 3.3.16, 3.3.17)
    /// and NFSv4.0 <c>READDIR</c> (RFC 7530 16.24).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server passes the client's cookie and cookie verifier to the host unchanged and returns the host's entry cookies
    /// and verifier to the client unchanged. Entry cookies must therefore be at least <see cref="NfsDirectoryPageEntry.MinimumCookie"/>
    /// (NFSv4 reserves 0, 1 and 2). A cookie of 0 means "start at the beginning"; the server answers NFSv4 cookies 1 and 2 with
    /// <c>NFS4ERR_BAD_COOKIE</c> without calling the host.
    /// </para>
    /// <para>
    /// The server places as many returned entries as fit in the client's byte limit and sets end-of-directory only when it sent
    /// every returned entry and the host reported the end. If the first entry does not fit, the client gets
    /// <c>NFS3ERR_TOOSMALL</c> / <c>NFS4ERR_TOOSMALL</c>. Report a cookie the host cannot resume from with
    /// <see cref="NfsReadDirectoryPageResponse.InvalidCookie"/> and a verifier that no longer matches with
    /// <see cref="NfsReadDirectoryPageResponse.StaleCookieVerifier"/> (<c>NFS3ERR_BAD_COOKIE</c> / <c>NFS4ERR_NOT_SAME</c>).
    /// </para>
    /// <para>
    /// Where the server only needs to know whether a directory is empty (RENAME over an existing directory) it reads a
    /// one-entry page through this interface rather than calling <c>INfsFileSystem.ReadDirectoryAsync</c>.
    /// </para>
    /// </remarks>
    public interface INfsDirectoryPaging
    {
        /// <summary>
        /// Reads the entries that follow a cookie.
        /// </summary>
        /// <param name="request">Request context naming the directory, cookie, verifier, and size limits.</param>
        /// <returns>The page, or an invalid-cookie or stale-verifier outcome.</returns>
        Task<NfsReadDirectoryPageResponse> ReadDirectoryPageAsync(NfsReadDirectoryPageRequest request);
    }
}
