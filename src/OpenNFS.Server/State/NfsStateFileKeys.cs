namespace OpenNFS.Server.State
{
    using System;
    using System.IO;

    /// <summary>
    /// Builds the file keys OpenNFS uses in an <see cref="INfsStateStore"/>.
    /// </summary>
    /// <remarks>
    /// A file key is the export path, a <c>|</c>, and the full source path without a trailing separator. Keys are
    /// compared case-insensitively. Every instance of a cluster must expose the same exports over the same source
    /// paths so that the same file yields the same key everywhere. This type is thread safe.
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
    }
}
