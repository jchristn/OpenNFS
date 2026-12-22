namespace OpenNFS.Server.Internal
{
    using System;
    using System.Buffers.Binary;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Shared mapping between the NFS directory-reading procedures and <see cref="INfsDirectoryPaging"/>.
    /// </summary>
    internal static class NfsDirectoryPagingSupport
    {
        /// <summary>
        /// Smallest XDR encoding of one directory entry in NFSv3 <c>entry3</c> and NFSv4 <c>entry4</c>: an 8-byte cookie, a
        /// one-byte name padded to 8 bytes with its length, an 8-byte fileid or 8 bytes of empty attributes, and the 4-byte
        /// next-entry discriminant.
        /// </summary>
        internal const int MinimumEncodedEntryLength = 28;

        /// <summary>
        /// Length of an NFS cookie verifier in bytes (<c>cookieverf3</c>, <c>verifier4</c>).
        /// </summary>
        internal const int CookieVerifierLength = 8;

        /// <summary>
        /// Converts a client byte budget to the most entries that could fit in it.
        /// </summary>
        /// <param name="byteBudget">The client's byte limit.</param>
        /// <returns>The entry bound, at least 1.</returns>
        internal static int ComputeMaximumEntryCount(uint byteBudget)
        {
            uint entries = byteBudget / MinimumEncodedEntryLength;
            if (entries < 1U)
            {
                return 1;
            }

            return entries > int.MaxValue ? int.MaxValue : (int)entries;
        }

        /// <summary>
        /// Reads a verifier the client sent as a big-endian 64-bit value.
        /// </summary>
        /// <param name="verifier">The verifier bytes, or null.</param>
        /// <returns>The value; 0 when absent or not 8 bytes long.</returns>
        internal static ulong ReadVerifier(byte[]? verifier)
        {
            if (verifier is null || verifier.Length != CookieVerifierLength)
            {
                return 0UL;
            }

            return BinaryPrimitives.ReadUInt64BigEndian(verifier);
        }

        /// <summary>
        /// Encodes a host verifier for the wire.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <returns>Eight big-endian bytes.</returns>
        internal static byte[] WriteVerifier(ulong verifier)
        {
            byte[] bytes = new byte[CookieVerifierLength];
            BinaryPrimitives.WriteUInt64BigEndian(bytes, verifier);
            return bytes;
        }

        /// <summary>
        /// Asks the host for one page.
        /// </summary>
        /// <param name="paging">The host capability.</param>
        /// <param name="directorySourcePath">The directory.</param>
        /// <param name="cookie">The client's cookie.</param>
        /// <param name="cookieVerifier">The client's verifier; ignored (sent as 0) when <paramref name="cookie"/> is 0.</param>
        /// <param name="entryByteBudget">The client's byte limit for the entry part of the reply, which bounds the entry count.</param>
        /// <param name="byteBudget">The client's byte limit for the whole reply, passed to the host as a hint.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The host's page.</returns>
        internal static async Task<NfsReadDirectoryPageResponse> ReadPageAsync(
            INfsDirectoryPaging paging,
            string directorySourcePath,
            ulong cookie,
            ulong cookieVerifier,
            uint entryByteBudget,
            uint byteBudget,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(paging);
            NfsReadDirectoryPageResponse page = await paging.ReadDirectoryPageAsync(
                new NfsReadDirectoryPageRequest(
                    directorySourcePath,
                    cookie,
                    cookie == 0UL ? 0UL : cookieVerifier,
                    ComputeMaximumEntryCount(entryByteBudget),
                    byteBudget,
                    cancellationToken)).ConfigureAwait(false);
            if (page is null)
            {
                throw new InvalidOperationException("The file system returned no directory page.");
            }

            return page;
        }
    }
}
