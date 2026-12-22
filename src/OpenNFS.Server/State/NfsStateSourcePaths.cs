namespace OpenNFS.Server.State
{
    using System;
    using System.IO;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Matches and rebases the source path inside path-based file keys, so state can follow an object the server
    /// renames or keeps after a removal.
    /// </summary>
    internal static class NfsStateSourcePaths
    {
        private const char PathKeySeparator = '|';

        internal static string Normalize(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            return Path.GetFullPath(sourcePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// Returns <paramref name="path"/> moved from under <paramref name="fromPath"/> to under <paramref name="toPath"/>,
        /// or null when it is neither <paramref name="fromPath"/> nor below it. The result is normalized.
        /// </summary>
        internal static string? Rebase(string path, string fromPath, string toPath)
        {
            return Rebase(path, fromPath, toPath, normalizeResult: true);
        }

        /// <summary>
        /// Like <see cref="Rebase(string, string, string)"/>; when <paramref name="normalizeResult"/> is false the result
        /// starts with <paramref name="toPath"/> as given, the form a filehandle provider reports.
        /// </summary>
        internal static string? Rebase(string path, string fromPath, string toPath, bool normalizeResult)
        {
            string prefix = normalizeResult ? Normalize(toPath) : toPath.TrimEnd('/', '\\');
            string normalizedPath = Normalize(path);
            string normalizedFrom = Normalize(fromPath);
            if (string.Equals(normalizedPath, normalizedFrom, StringComparison.Ordinal))
            {
                return normalizeResult ? prefix : toPath;
            }

            if (normalizedPath.Length > normalizedFrom.Length
                && normalizedPath.StartsWith(normalizedFrom, StringComparison.Ordinal)
                && NfsSourcePath.IsSeparator(normalizedPath[normalizedFrom.Length]))
            {
                return prefix + normalizedPath.Substring(normalizedFrom.Length);
            }

            return null;
        }

        internal static bool AreSamePath(string left, string right)
        {
            return string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
        }

        /// <summary>
        /// Rebases the path of a key made of an export path, <paramref name="separator"/>, and a source path. Returns
        /// null for identity keys and for keys whose path is not affected.
        /// </summary>
        internal static string? RebaseKey(string fileKey, char separator, string fromPath, string toPath, bool normalizeResult)
        {
            if (!TrySplit(fileKey, separator, out string exportPath, out string sourcePath))
            {
                return null;
            }

            string? rebased = Rebase(sourcePath, fromPath, toPath, normalizeResult);
            return rebased is null ? null : exportPath + separator + rebased;
        }

        internal static string? RebasePathKey(string fileKey, string fromPath, string toPath)
        {
            return RebaseKey(fileKey, PathKeySeparator, fromPath, toPath, normalizeResult: true);
        }

        /// <summary>
        /// Returns true when a key made of an export path, <paramref name="separator"/>, and a source path names
        /// <paramref name="sourcePath"/> in any export.
        /// </summary>
        internal static bool KeyNames(string fileKey, char separator, string sourcePath)
        {
            return TrySplit(fileKey, separator, out _, out string keyPath) && AreSamePath(keyPath, sourcePath);
        }

        internal static bool PathKeyNames(string fileKey, string sourcePath)
        {
            return KeyNames(fileKey, PathKeySeparator, sourcePath);
        }

        private static bool TrySplit(string fileKey, char separator, out string exportPath, out string sourcePath)
        {
            exportPath = string.Empty;
            sourcePath = string.Empty;
            if (string.IsNullOrEmpty(fileKey) || NfsStateFileKeys.IsIdentityKey(fileKey))
            {
                return false;
            }

            int index = fileKey.IndexOf(separator, StringComparison.Ordinal);
            if (index <= 0 || index == fileKey.Length - 1)
            {
                return false;
            }

            exportPath = fileKey.Substring(0, index);
            sourcePath = fileKey.Substring(index + 1);
            return true;
        }
    }
}
