namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// OpenNFS.Client MOUNT v3 compliance cases (RFC 1813 5.2) against an in-process server and against Linux knfsd.
    /// </summary>
    internal static class MountV3ClientCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.MountV3;

        private static readonly string[] AllProcedures = new[] { "NULL", "MNT", "DUMP", "UMNT", "UMNTALL", "EXPORT" };

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(Protocol, "ClientMountProcedures", "RFC 1813 5.2: the client pings MOUNT, mounts with handle and flavors, lists mounts and exports, unmounts, and maps MNT3ERR_NOENT and MNT3ERR_ACCES", AllProcedures, InProcessAsync, new[] { "MNT:MNT3ERR_NOENT", "MNT:MNT3ERR_ACCES" }),
                ComplianceCases.Client(Protocol, "ClientMountAgainstLinuxKnfsd", "RFC 1813 5.2: the client's MOUNT calls interoperate with Linux rpc.mountd", AllProcedures, KnfsdAsync, new[] { "MNT:MNT3ERR_NOENT" }, TestCategories.Interop, V3KnfsdContainer.SkipReason),
            };
        }

        private static async Task InProcessAsync(CancellationToken cancellationToken)
        {
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: false, cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = V3ClientScenario.Connect(server.NfsPort, server.MountPort);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingMountV3Async(cancellationToken).ConfigureAwait(false);

            OpenNfsMountV3Result mount = await client.Exports.MountV3Async(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            V3Expect.True(mount.IsSuccess && mount.RootFileHandle.Length > 0 && mount.SupportedAuthenticationFlavors.Contains(OpenNfsRpcAuthenticationFlavor.AuthSys), "Client MNT: expected a handle and AUTH_SYS among the flavors, got " + mount.Status + ".");
            OpenNfsMountV3Result missing = await client.Exports.MountV3Async("/not-exported", cancellationToken).ConfigureAwait(false);
            V3Expect.True(missing.Status == OpenNfsMountV3Status.NoEntry, "Client MNT of an unexported path: expected NoEntry, got " + missing.Status + ".");
            OpenNfsMountV3Result denied = await client.Exports.MountV3Async(V3ComplianceServer.DeniedExportPath, cancellationToken).ConfigureAwait(false);
            V3Expect.True(denied.Status == OpenNfsMountV3Status.AccessDenied, "Client MNT of a denied export: expected AccessDenied, got " + denied.Status + ".");

            IReadOnlyList<OpenNfsMountedExportV3Entry> mounts = await client.Exports.ListMountsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(mounts.Any(entry => entry.ExportPath == V3ComplianceServer.ExportPath && entry.HostName.Length > 0), "Client DUMP must list the mount with a host name.");
            IReadOnlyList<OpenNfsExportV3Entry> exports = await client.Exports.ListExportsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(exports.Any(entry => entry.ExportPath == V3ComplianceServer.ReadOnlyExportPath) && exports.All(entry => entry.AuthorizedClientGroups is not null), "Client EXPORT must list the exports with their groups.");

            await client.Exports.UnmountV3Async(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            mounts = await client.Exports.ListMountsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(!mounts.Any(entry => entry.ExportPath == V3ComplianceServer.ExportPath), "Client UMNT must remove the mount entry.");
            _ = await client.Exports.MountV3Async(V3ComplianceServer.OtherExportPath, cancellationToken).ConfigureAwait(false);
            await client.Exports.UnmountAllV3Async(cancellationToken).ConfigureAwait(false);
            mounts = await client.Exports.ListMountsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(mounts.Count == 0, "Client UMNTALL must remove every entry, " + mounts.Count + " remain.");
        }

        private static async Task KnfsdAsync(CancellationToken cancellationToken)
        {
            await using V3KnfsdContainer container = await V3KnfsdContainer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = V3KnfsdContainer.CreateClient();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingMountV3Async(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<OpenNfsExportV3Entry> exports = await client.Exports.ListExportsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(exports.Any(entry => entry.ExportPath == V3KnfsdContainer.ExportPath), "knfsd EXPORT must list /export, got " + string.Join(", ", exports.Select(entry => entry.ExportPath)) + ".");
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async(V3KnfsdContainer.ExportPath, cancellationToken).ConfigureAwait(false);
            V3Expect.True(mount.IsSuccess && mount.RootFileHandle.Length > 0 && mount.SupportedAuthenticationFlavors.Count > 0, "knfsd MNT: " + mount.Status);
            OpenNfsMountV3Result missing = await client.Exports.MountV3Async("/not-exported", cancellationToken).ConfigureAwait(false);
            V3Expect.True(!missing.IsSuccess, "knfsd MNT of an unexported path must fail, got " + missing.Status + ".");
            IReadOnlyList<OpenNfsMountedExportV3Entry> mounts = await client.Exports.ListMountsV3Async(cancellationToken).ConfigureAwait(false);
            V3Expect.True(mounts.Any(entry => entry.ExportPath == V3KnfsdContainer.ExportPath), "knfsd DUMP must list the mount.");
            await client.Exports.UnmountV3Async(V3KnfsdContainer.ExportPath, cancellationToken).ConfigureAwait(false);
            await client.Exports.UnmountAllV3Async(cancellationToken).ConfigureAwait(false);
        }
    }
}
