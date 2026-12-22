namespace Test.Shared.Compliance
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;

    /// <summary>
    /// Runs one OpenNFS.Client compliance case body against a fresh <see cref="V3ComplianceServer"/>: the client is
    /// connected to the server's MOUNT and NFS listeners and the body receives the root handle of
    /// <see cref="V3ComplianceServer.ExportPath"/> as MNT returned it to the client.
    /// </summary>
    internal static class V3ClientScenario
    {
        /// <summary>
        /// Runs a body.
        /// </summary>
        /// <param name="body">Body receiving the server, the client and the export root handle.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the body has run and the server has stopped.</returns>
        internal static async Task RunAsync(
            Func<V3ComplianceServer, OpenNfsClient, byte[], CancellationToken, Task> body,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(body);
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: true, cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = Connect(server.NfsPort, server.MountPort);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            V3Expect.True(mount.IsSuccess, "Client MNT of " + V3ComplianceServer.ExportPath + " failed with " + mount.Status + ".");
            await body(server, client, mount.RootFileHandle.ToArray(), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Builds a client for loopback listeners. NLM calls go to the primary endpoint, so a client for NLM passes
        /// the NLM port as <paramref name="primaryPort"/>.
        /// </summary>
        /// <param name="primaryPort">Port of the primary (NFS or NLM) endpoint.</param>
        /// <param name="mountPort">MOUNT port.</param>
        /// <returns>The client, not yet connected.</returns>
        internal static OpenNfsClient Connect(int primaryPort, int mountPort)
        {
            return new OpenNfsClientBuilder()
                .WithPrimaryEndpoint("127.0.0.1", primaryPort)
                .WithMountEndpoint("127.0.0.1", mountPort)
                .Build();
        }
    }
}
