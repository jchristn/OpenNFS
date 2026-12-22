namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Keeps the createverf3 of an EXCLUSIVE CREATE (RFC 1813 3.3.8) so a retransmitted request with the same verifier
    /// succeeds on the file it created while any other verifier gets NFS3ERR_EXIST. When the host can set timestamps the
    /// verifier is stored in the new file's atime (first four bytes) and mtime (last four bytes), as the RFC suggests;
    /// otherwise it is kept in memory for the life of the server.
    /// </summary>
    internal sealed class Nfs3ExclusiveCreateSupport
    {
        private readonly OpenNfsServer _Server;

        private readonly ConcurrentDictionary<string, ulong> _InMemory = new ConcurrentDictionary<string, ulong>(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new instance of the <see cref="Nfs3ExclusiveCreateSupport"/> class.
        /// </summary>
        /// <param name="server">The server.</param>
        internal Nfs3ExclusiveCreateSupport(OpenNfsServer server)
        {
            _Server = server ?? throw new ArgumentNullException(nameof(server));
        }

        /// <summary>
        /// Gets whether an existing file was created by an EXCLUSIVE CREATE with this verifier.
        /// </summary>
        /// <param name="existing">The existing file.</param>
        /// <param name="verifier">The request's verifier.</param>
        /// <returns>True when the verifier matches.</returns>
        internal bool Matches(NfsPathInfo existing, createverf3? verifier)
        {
            ArgumentNullException.ThrowIfNull(existing);
            if (existing.Kind != NfsPathKind.File || !TryRead(verifier, out ulong value))
            {
                return false;
            }

            if (_InMemory.TryGetValue(existing.Path, out ulong remembered))
            {
                return remembered == value;
            }

            if (_Server.Capabilities.TrackedAttributeMutation is null
                || existing.AccessTimeUtc is null
                || existing.ModificationTimeUtc is null)
            {
                return false;
            }

            return existing.AccessTimeUtc.Value.ToUnixTimeSeconds() == (long)(value >> 32)
                && existing.ModificationTimeUtc.Value.ToUnixTimeSeconds() == (long)(value & 0xFFFFFFFFUL);
        }

        /// <summary>
        /// Records the verifier of a file an EXCLUSIVE CREATE has just made.
        /// </summary>
        /// <param name="created">The new file.</param>
        /// <param name="verifier">The request's verifier.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The file's information after the verifier was stored.</returns>
        internal async Task<NfsPathInfo> StoreAsync(NfsPathInfo created, createverf3? verifier, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(created);
            if (!TryRead(verifier, out ulong value))
            {
                return created;
            }

            INfsAttributeMutation? mutation = _Server.Capabilities.TrackedAttributeMutation;
            if (mutation is not null)
            {
                try
                {
                    NfsSetAttributesResponse response = await mutation.SetAttributesAsync(
                        new NfsSetAttributesRequest(
                            created.Path,
                            NfsPathKind.File,
                            accessTimeUtc: DateTimeOffset.FromUnixTimeSeconds((long)(value >> 32)),
                            modificationTimeUtc: DateTimeOffset.FromUnixTimeSeconds((long)(value & 0xFFFFFFFFUL)),
                            cancellationToken: cancellationToken)).ConfigureAwait(false);
                    if (response?.PathInfo is not null)
                    {
                        return response.PathInfo;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException || exception is System.IO.IOException || exception is NotSupportedException)
                {
                    // Fall back to the in-memory record below.
                }
            }

            _InMemory[created.Path] = value;
            return created;
        }

        private static bool TryRead(createverf3? verifier, out ulong value)
        {
            byte[]? bytes = verifier?.Value;
            if (bytes is null || bytes.Length != 8)
            {
                value = 0;
                return false;
            }

            value = BinaryPrimitives.ReadUInt64BigEndian(bytes);
            return true;
        }
    }
}
