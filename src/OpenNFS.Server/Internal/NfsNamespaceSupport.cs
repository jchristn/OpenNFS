namespace OpenNFS.Server.Internal
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Namespace queries shared by the protocol paths that must not interpret opaque source identifiers.
    /// </summary>
    internal static class NfsNamespaceSupport
    {
        /// <summary>
        /// Finds the export definition whose client-visible path is <paramref name="exportPath"/>.
        /// </summary>
        /// <param name="server">The server.</param>
        /// <param name="exportPath">The export path a filehandle was minted for.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The export, or null when it is no longer configured.</returns>
        internal static async Task<OpenNfsExportDefinition?> FindExportAsync(
            OpenNfsServer server,
            string exportPath,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            IReadOnlyList<OpenNfsExportDefinition> exports = await server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < exports.Count; index++)
            {
                if (string.Equals(exports[index].ExportPath, exportPath, StringComparison.Ordinal))
                {
                    return exports[index];
                }
            }

            return null;
        }

        /// <summary>
        /// Reports whether the directory <paramref name="startSourcePath"/> is <paramref name="ancestorSourcePath"/> or lies
        /// beneath it, by walking parents through <see cref="INfsObjectIdentity.GetParentAsync"/>. Used to refuse moving a
        /// directory beneath itself without parsing identifiers. The walk stops at the export root, at a missing parent,
        /// or when it revisits an identifier.
        /// </summary>
        /// <param name="server">The server; its file system must implement <see cref="INfsObjectIdentity"/>.</param>
        /// <param name="export">The export both objects belong to.</param>
        /// <param name="startSourcePath">The directory to start from.</param>
        /// <param name="ancestorSourcePath">The candidate ancestor.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when <paramref name="startSourcePath"/> is the ancestor or a descendant of it.</returns>
        internal static async Task<bool> IsSameOrBeneathAsync(
            OpenNfsServer server,
            OpenNfsExportDefinition export,
            string startSourcePath,
            string ancestorSourcePath,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(export);
            INfsObjectIdentity identity = server.Settings.InstrumentedObjectIdentity
                ?? throw new InvalidOperationException("The configured file system does not implement INfsObjectIdentity.");

            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            string current = startSourcePath;
            while (visited.Add(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (NfsObjectIdentitySupport.IsSameObject(current, ancestorSourcePath))
                {
                    return true;
                }

                if (NfsObjectIdentitySupport.IsSameObject(current, export.SourcePath))
                {
                    return false;
                }

                NfsGetParentResponse parent = await identity.GetParentAsync(
                    new NfsGetParentRequest(export.ExportPath, export.SourcePath, current, cancellationToken)).ConfigureAwait(false);
                if (parent.Parent is null || !parent.Parent.Exists)
                {
                    return false;
                }

                current = parent.Parent.Path;
            }

            return false;
        }

        /// <summary>
        /// Reports whether a directory has no entries, reading a one-entry page when the host supports paging and the whole
        /// directory otherwise.
        /// </summary>
        /// <param name="server">The server.</param>
        /// <param name="directorySourcePath">The directory.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the directory is empty.</returns>
        internal static async Task<bool> IsDirectoryEmptyAsync(
            OpenNfsServer server,
            string directorySourcePath,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            INfsDirectoryPaging? paging = server.Settings.InstrumentedDirectoryPaging;
            if (paging is not null)
            {
                NfsReadDirectoryPageResponse page = await paging.ReadDirectoryPageAsync(
                    new NfsReadDirectoryPageRequest(
                        directorySourcePath,
                        cookie: 0UL,
                        cookieVerifier: 0UL,
                        maximumEntryCount: 1,
                        byteCountHint: 0U,
                        cancellationToken)).ConfigureAwait(false);
                if (page.Status == NfsReadDirectoryPageStatus.Ok)
                {
                    return page.Entries.Count == 0;
                }
            }

            NfsReadDirectoryResponse listing = await server.Settings.InstrumentedFileSystem.ReadDirectoryAsync(
                new NfsReadDirectoryRequest(directorySourcePath, cancellationToken)).ConfigureAwait(false);
            return listing.Entries.Count == 0;
        }
    }
}
