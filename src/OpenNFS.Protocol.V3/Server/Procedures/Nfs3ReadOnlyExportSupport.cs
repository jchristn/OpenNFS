namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;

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

            OpenNfsExportDefinition? export =
                await NfsNamespaceSupport.FindExportAsync(server, target.ExportPath, cancellationToken).ConfigureAwait(false);
            return export?.ReadOnly == true;
        }
    }
}
