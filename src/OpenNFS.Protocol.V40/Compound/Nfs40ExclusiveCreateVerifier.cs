namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Buffers.Binary;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;

    /// <summary>
    /// Keeps the EXCLUSIVE4 create verifier of an NFSv4.0 OPEN in the seconds of time_access and time_modify of the new
    /// file (RFC 7530 16.16.5), as the NFSv4.1 server and knfsd do.
    /// </summary>
    internal static class Nfs40ExclusiveCreateVerifier
    {
        /// <summary>
        /// Gets the attributes that hold the verifier, reported in the OPEN attrset.
        /// </summary>
        internal static int[] AttributeIds
        {
            get
            {
                return new[] { (int)Nfs40Constants.FATTR4_TIME_ACCESS_SET, (int)Nfs40Constants.FATTR4_TIME_MODIFY_SET };
            }
        }

        /// <summary>
        /// Converts an 8-byte verifier to the access and modification times that store it.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="accessTime">Access time holding the first four bytes.</param>
        /// <param name="modifyTime">Modification time holding the last four bytes.</param>
        internal static void ToTimes(byte[] verifier, out DateTimeOffset accessTime, out DateTimeOffset modifyTime)
        {
            uint first = BinaryPrimitives.ReadUInt32BigEndian(verifier.AsSpan(0, 4));
            uint second = BinaryPrimitives.ReadUInt32BigEndian(verifier.AsSpan(4, 4));
            accessTime = DateTimeOffset.FromUnixTimeSeconds(first);
            modifyTime = DateTimeOffset.FromUnixTimeSeconds(second);
        }

        /// <summary>
        /// Gets whether a file's times hold the verifier.
        /// </summary>
        /// <param name="pathInfo">The existing file.</param>
        /// <param name="verifier">The verifier of the OPEN.</param>
        /// <returns>True when the file was created by an exclusive OPEN with this verifier.</returns>
        internal static bool Matches(NfsPathInfo pathInfo, byte[] verifier)
        {
            ToTimes(verifier, out DateTimeOffset accessTime, out DateTimeOffset modifyTime);
            return pathInfo.AccessTimeUtc.HasValue
                && pathInfo.ModificationTimeUtc.HasValue
                && pathInfo.AccessTimeUtc.Value.ToUnixTimeSeconds() == accessTime.ToUnixTimeSeconds()
                && pathInfo.ModificationTimeUtc.Value.ToUnixTimeSeconds() == modifyTime.ToUnixTimeSeconds();
        }
    }
}
