namespace Test.Shared.Compliance
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs one NFSv3 compliance case body against a fresh <see cref="V3ComplianceServer"/> with an NFSv3 connection and
    /// the mounted root filehandle of <see cref="V3ComplianceServer.ExportPath"/>; the server is disposed afterwards.
    /// </summary>
    internal static class V3Scenario
    {
        /// <summary>
        /// Runs a body.
        /// </summary>
        /// <param name="body">Body receiving the server, the NFSv3 connection and the export root handle.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the body has run and the server has stopped.</returns>
        internal static async Task RunAsync(
            Func<V3ComplianceServer, V3ComplianceConnection, byte[], CancellationToken, Task> body,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(body);
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: true, cancellationToken).ConfigureAwait(false);
            byte[] root = await server.MountAsync(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            await using V3ComplianceConnection nfs = await V3ComplianceConnection.ConnectNfsAsync(server, cancellationToken).ConfigureAwait(false);
            await body(server, nfs, root, cancellationToken).ConfigureAwait(false);
        }
    }
}
