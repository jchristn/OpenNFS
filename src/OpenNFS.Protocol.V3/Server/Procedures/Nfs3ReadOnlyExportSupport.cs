namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Read-only export checks for NFSv3. RFC 1813 lists NFS3ERR_ROFS ("a modifying operation was attempted on a
    /// read-only file system") for SETATTR, WRITE, CREATE, MKDIR, SYMLINK, MKNOD, REMOVE, RMDIR, RENAME and LINK, and
    /// ACCESS (RFC 1813 3.3.4) must not grant modify, extend or delete rights the server would refuse.
    /// </summary>
    internal static class Nfs3ReadOnlyExportSupport
    {
        /// <summary>
        /// Gets whether the export that holds a resolved object is read-only.
        /// </summary>
        /// <param name="server">The server.</param>
        /// <param name="target">The resolved object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the export is configured read-only.</returns>
        internal static async Task<bool> IsReadOnlyAsync(OpenNfsServer server, NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(target);

            // Only the configured read-only flag matters here, so the provider's definitions are read as they are: the
            // source path checks of OpenNfsServer.GetExportsAsync belong to MOUNT and handle creation, not to every
            // modifying call.
            NfsGetExportsResponse? exports =
                await server.Settings.ExportProvider.GetExportsAsync(new NfsGetExportsRequest(cancellationToken)).ConfigureAwait(false);
            if (exports is null)
            {
                return false;
            }

            for (int index = 0; index < exports.Exports.Count; index++)
            {
                OpenNfsExportDefinition? export = exports.Exports[index];
                if (export is not null && string.Equals(export.ExportPath, target.ExportPath, StringComparison.Ordinal))
                {
                    return export.ReadOnly;
                }
            }

            return false;
        }
    }
}
