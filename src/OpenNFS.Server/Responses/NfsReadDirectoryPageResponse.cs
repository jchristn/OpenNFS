namespace OpenNFS.Server.Responses
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Response context for <c>INfsDirectoryPaging.ReadDirectoryPageAsync</c>: one page of entries, an end-of-directory flag,
    /// and the cookie verifier the client must send back with any cookie from this page.
    /// </summary>
    public sealed class NfsReadDirectoryPageResponse
    {
        private readonly NfsDirectoryPageEntry[] _Entries;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReadDirectoryPageResponse"/> class for a successful read.
        /// </summary>
        /// <param name="entries">
        /// Entries that follow the requested cookie, in directory order. At most the request's maximum entry count is used;
        /// the server sends as many as fit in the client's byte limit and the client resumes after the last one it received,
        /// so a host must accept any returned entry cookie as a resume position.
        /// </param>
        /// <param name="endOfDirectory">Whether <paramref name="entries"/> ends with the last entry of the directory.</param>
        /// <param name="cookieVerifier">
        /// Verifier for the cookies in this page, as a big-endian 64-bit value. Change it when earlier cookies stop being valid.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="entries"/> contains a null entry.</exception>
        public NfsReadDirectoryPageResponse(IReadOnlyList<NfsDirectoryPageEntry> entries, bool endOfDirectory, ulong cookieVerifier)
        {
            ArgumentNullException.ThrowIfNull(entries);
            _Entries = new NfsDirectoryPageEntry[entries.Count];
            for (int index = 0; index < entries.Count; index++)
            {
                _Entries[index] = entries[index] ?? throw new ArgumentException("The directory page cannot contain null entries.", nameof(entries));
            }

            Status = NfsReadDirectoryPageStatus.Ok;
            EndOfDirectory = endOfDirectory;
            CookieVerifier = cookieVerifier;
        }

        private NfsReadDirectoryPageResponse(NfsReadDirectoryPageStatus status)
        {
            _Entries = Array.Empty<NfsDirectoryPageEntry>();
            Status = status;
        }

        /// <summary>
        /// Gets the outcome of the read.
        /// </summary>
        public NfsReadDirectoryPageStatus Status { get; }

        /// <summary>
        /// Gets the entries of the page. Empty when <see cref="Status"/> is not <see cref="NfsReadDirectoryPageStatus.Ok"/>.
        /// </summary>
        public IReadOnlyList<NfsDirectoryPageEntry> Entries
        {
            get
            {
                return _Entries;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the page ends with the last entry of the directory.
        /// </summary>
        public bool EndOfDirectory { get; }

        /// <summary>
        /// Gets the verifier for the cookies in this page.
        /// </summary>
        public ulong CookieVerifier { get; }

        /// <summary>
        /// Creates a response reporting that the requested cookie is not a valid resume position.
        /// </summary>
        /// <returns>The response.</returns>
        public static NfsReadDirectoryPageResponse InvalidCookie()
        {
            return new NfsReadDirectoryPageResponse(NfsReadDirectoryPageStatus.InvalidCookie);
        }

        /// <summary>
        /// Creates a response reporting that the supplied cookie verifier no longer matches the directory.
        /// </summary>
        /// <returns>The response.</returns>
        public static NfsReadDirectoryPageResponse StaleCookieVerifier()
        {
            return new NfsReadDirectoryPageResponse(NfsReadDirectoryPageStatus.StaleCookieVerifier);
        }
    }
}
