namespace OpenNFS.Protocol.V40.Compound
{
    using System.IO;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;

    internal static class Nfs40CompoundFileKeySupport
    {
        /// <summary>
        /// Path-based key used for hosts whose source identifiers are paths.
        /// </summary>
        /// <param name="exportPath">The export path.</param>
        /// <param name="sourcePath">The source path.</param>
        /// <returns>The key.</returns>
        internal static string BuildOpenFileKey(string exportPath, string sourcePath)
        {
            return exportPath + "|" + Path.GetFullPath(sourcePath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// Builds the key open, lock, and delegation state is stored under. Hosts that implement <c>INfsObjectIdentity</c>
        /// get a key from the object's stable identity (it never parses the source identifier); other hosts keep the
        /// path-based key.
        /// </summary>
        /// <param name="opaqueIdentity">Whether the host's source identifiers are opaque.</param>
        /// <param name="target">The object's target.</param>
        /// <param name="pathInfo">Fresh path information for the object, or null.</param>
        /// <returns>The key.</returns>
        internal static string BuildOpenFileKey(bool opaqueIdentity, NfsFileHandleTarget target, NfsPathInfo? pathInfo)
        {
            if (!opaqueIdentity)
            {
                return BuildOpenFileKey(target.ExportPath, target.SourcePath);
            }

            return NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(target, pathInfo));
        }

        internal static bool TrySplitOpenFileKey(string fileKey, out string exportPath, out string sourcePath)
        {
            int separator = fileKey.IndexOf('|', System.StringComparison.Ordinal);
            if (separator <= 0 || separator == fileKey.Length - 1)
            {
                exportPath = string.Empty;
                sourcePath = string.Empty;
                return false;
            }

            exportPath = fileKey.Substring(0, separator);
            sourcePath = fileKey.Substring(separator + 1);
            return true;
        }
    }
}
