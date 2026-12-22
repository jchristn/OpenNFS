namespace OpenNFS.Server
{
    using System;

    /// <summary>
    /// One entry of a paged directory read: a name, the child's path information, and the cookie a client sends to resume
    /// reading after this entry.
    /// </summary>
    public sealed class NfsDirectoryPageEntry
    {
        /// <summary>
        /// The smallest cookie value a host may assign to an entry. NFSv4 reserves cookie values 0, 1 and 2
        /// (RFC 7530 16.24.4); NFSv3 reserves 0. The server passes host cookies to clients unchanged, so every entry cookie
        /// must be at least this value.
        /// </summary>
        public const ulong MinimumCookie = 3UL;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsDirectoryPageEntry"/> class.
        /// </summary>
        /// <param name="name">Single entry name beneath the directory.</param>
        /// <param name="pathInfo">Resolved information about the child (its <see cref="NfsPathInfo.Path"/> is the child's source identifier).</param>
        /// <param name="cookie">
        /// Resume position after this entry. Must be stable for as long as the directory's cookie verifier is unchanged.
        /// Minimum value: <see cref="MinimumCookie"/>.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="pathInfo"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="cookie"/> is less than <see cref="MinimumCookie"/>.</exception>
        public NfsDirectoryPageEntry(string name, NfsPathInfo pathInfo, ulong cookie)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(pathInfo);
            if (cookie < MinimumCookie)
            {
                throw new ArgumentOutOfRangeException(nameof(cookie), cookie, "Directory entry cookies must be at least " + MinimumCookie + "; values 0, 1 and 2 are reserved by RFC 7530 16.24.4.");
            }

            Name = name;
            PathInfo = pathInfo;
            Cookie = cookie;
        }

        /// <summary>
        /// Gets the single entry name beneath the directory.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the resolved information about the child.
        /// </summary>
        public NfsPathInfo PathInfo { get; }

        /// <summary>
        /// Gets the resume position after this entry.
        /// </summary>
        public ulong Cookie { get; }
    }
}
