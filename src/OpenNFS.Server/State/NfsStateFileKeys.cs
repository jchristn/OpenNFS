namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Builds the file keys OpenNFS uses in an <see cref="INfsStateStore"/>.
    /// </summary>
    /// <remarks>
    /// When the host implements <see cref="Abstractions.Capabilities.INfsObjectIdentity"/>, a file key is built from the
    /// object's stable identity (<see cref="NfsFileHandleIdentity"/>): <c>id|</c>, the scheme length, the scheme, and the
    /// value. It never contains a local path, so a store can persist it and compare it across instances, and keys are
    /// compared ordinally. Otherwise a file key is the export path, a <c>|</c>, and the full source path without a
    /// trailing separator, compared case-insensitively; every instance must then expose the same exports over the same
    /// source paths. Use <see cref="AreSame"/> or <see cref="Comparer"/> to compare keys. This type is thread safe.
    /// </remarks>
    public static class NfsStateFileKeys
    {
        /// <summary>
        /// Builds the file key for an export path and source path.
        /// </summary>
        /// <param name="exportPath">The export path.</param>
        /// <param name="sourcePath">The host source path of the file.</param>
        /// <returns>The file key.</returns>
        /// <exception cref="ArgumentException">Thrown when either value is null, empty, or whitespace.</exception>
        public static string Create(string exportPath, string sourcePath)
        {
            NfsStateGuard.RequireText(exportPath, nameof(exportPath));
            NfsStateGuard.RequireText(sourcePath, nameof(sourcePath));
            return exportPath + "|" + Path.GetFullPath(sourcePath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// Builds the file key for a resolved filehandle target.
        /// </summary>
        /// <param name="target">The resolved target.</param>
        /// <returns>The file key.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        public static string Create(NfsFileHandleTarget target)
        {
            ArgumentNullException.ThrowIfNull(target);
            return Create(target.ExportPath, target.SourcePath);
        }

        /// <summary>
        /// Builds the file key for an object's stable identity, as used for hosts that implement
        /// <see cref="Abstractions.Capabilities.INfsObjectIdentity"/>.
        /// </summary>
        /// <param name="identity">The object's stable identity.</param>
        /// <returns>The file key.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="identity"/> is null.</exception>
        public static string Create(NfsFileHandleIdentity identity)
        {
            ArgumentNullException.ThrowIfNull(identity);
            return NfsObjectIdentitySupport.BuildStateKey(identity);
        }

        /// <summary>
        /// Builds the file key for a resolved filehandle target the way the server does: from the target's stable identity
        /// when <paramref name="opaqueIdentity"/> is true, otherwise from its export and source path.
        /// </summary>
        /// <param name="target">The resolved target.</param>
        /// <param name="opaqueIdentity">True when the host implements <see cref="Abstractions.Capabilities.INfsObjectIdentity"/>.</param>
        /// <returns>The file key.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        public static string Create(NfsFileHandleTarget target, bool opaqueIdentity)
        {
            ArgumentNullException.ThrowIfNull(target);
            return opaqueIdentity
                ? NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(target, null))
                : Create(target.ExportPath, target.SourcePath);
        }

        /// <summary>
        /// Gets a comparer that applies <see cref="AreSame"/>.
        /// </summary>
        public static IEqualityComparer<string> Comparer => NfsStateFileKeyComparer.Instance;

        /// <summary>
        /// Compares two file keys: identity keys ordinally, path keys case-insensitively.
        /// </summary>
        /// <param name="left">The first key.</param>
        /// <param name="right">The second key.</param>
        /// <returns>True when both keys name the same file.</returns>
        public static bool AreSame(string? left, string? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return IsIdentityKey(left) || IsIdentityKey(right)
                ? string.Equals(left, right, StringComparison.Ordinal)
                : string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsIdentityKey(string key)
        {
            return key.StartsWith("id|", StringComparison.Ordinal);
        }
    }
}
