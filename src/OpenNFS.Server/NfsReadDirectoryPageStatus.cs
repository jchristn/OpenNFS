namespace OpenNFS.Server
{
    /// <summary>
    /// Outcome of a paged directory read (see <c>INfsDirectoryPaging.ReadDirectoryPageAsync</c>).
    /// </summary>
    public enum NfsReadDirectoryPageStatus
    {
        /// <summary>
        /// The page was read. Maps to <c>NFS3_OK</c> / <c>NFS4_OK</c>.
        /// </summary>
        Ok = 0,

        /// <summary>
        /// The cookie does not name a position the host can resume from.
        /// Maps to <c>NFS3ERR_BAD_COOKIE</c> (RFC 1813) and <c>NFS4ERR_BAD_COOKIE</c> (RFC 7530).
        /// </summary>
        InvalidCookie = 1,

        /// <summary>
        /// The cookie verifier no longer matches the directory, so earlier cookies are not valid.
        /// Maps to <c>NFS3ERR_BAD_COOKIE</c> (RFC 1813 3.3.16) and <c>NFS4ERR_NOT_SAME</c> (RFC 7530 16.24.4).
        /// </summary>
        StaleCookieVerifier = 2,
    }
}
