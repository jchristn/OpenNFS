namespace OpenNFS.Server.Internal
{
    using System;
    using System.Buffers.Binary;

    /// <summary>
    /// The holder of a conflicting lock as LOCK4denied names it (RFC 7530 16.10.2, RFC 8881 18.10.2).
    /// </summary>
    internal static class NfsLockHolderDescription
    {
        /// <summary>
        /// The most owner bytes named over NFSv4.1. The Linux NFSv4.1 client reserves reply space for an owner of the length it uses itself, 20 bytes,
        /// and turns a refusal with a longer one into EIO instead of EAGAIN. The field only informs, so a longer owner is cut.
        /// </summary>
        internal const int MaximumOwnerBytes = 20;

        private const int ClientIdBytes = 8;

        /// <summary>
        /// Splits a holder into the client ID and the owner. Handles of NFSv4 owners begin with the client ID, whichever
        /// minor version the holder uses; an NLM holder has none and gets client ID 0.
        /// </summary>
        internal static (ulong ClientId, byte[] Owner) Create(NfsLockOwner holder)
        {
            ArgumentNullException.ThrowIfNull(holder);
            ReadOnlySpan<byte> handle = holder.OwnerHandle.Span;
            ulong clientId = 0UL;
            if (handle.Length >= ClientIdBytes
                && (holder.CallerName.StartsWith("nfs4:", StringComparison.Ordinal) || holder.CallerName.StartsWith("nfs41:", StringComparison.Ordinal)))
            {
                clientId = BinaryPrimitives.ReadUInt64BigEndian(handle);
                handle = handle[ClientIdBytes..];
            }

            return (clientId, handle.ToArray());
        }

        /// <summary>
        /// Returns the key the NFSv4 state managers give the owner inside its client.
        /// </summary>
        internal static string CreateOwnerKey(NfsLockOwner owner)
        {
            return Convert.ToHexString(Create(owner).Owner);
        }

        /// <summary>
        /// Cuts an owner to the length every NFSv4.1 client can read. The NFSv4.0 client of Linux reads a longer one.
        /// </summary>
        internal static byte[] Shorten(ReadOnlySpan<byte> owner)
        {
            return owner[..Math.Min(owner.Length, MaximumOwnerBytes)].ToArray();
        }
    }
}
