namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System.Text;

    /// <summary>
    /// Component-name limits for NFSv3. PATHCONF reports name_max and no_trunc TRUE, so RFC 1813 2.x (filename rule 4)
    /// and the LOOKUP, CREATE, MKDIR, SYMLINK, MKNOD, REMOVE, RMDIR, RENAME and LINK error lists require
    /// NFS3ERR_NAMETOOLONG for a longer name.
    /// </summary>
    internal static class Nfs3NameSupport
    {
        /// <summary>
        /// The name_max value PATHCONF reports, in bytes of the encoded name.
        /// </summary>
        internal const uint NameMaximum = 255;

        /// <summary>
        /// Gets whether a component name is longer than <see cref="NameMaximum"/> bytes in UTF-8.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>True when the name is too long.</returns>
        internal static bool IsTooLong(string name)
        {
            return name is not null && Encoding.UTF8.GetByteCount(name) > NameMaximum;
        }
    }
}
