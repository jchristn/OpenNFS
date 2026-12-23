namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-process OpenNFS server for the MOUNT, NFSv3, NLM and NSM compliance cases: LocalNfsFileSystem over a
    /// temporary directory with a writable export <c>/export</c>, a second writable export <c>/other</c> (for
    /// NFS3ERR_XDEV) and a read-only export <c>/ro</c> (for NFS3ERR_ROFS), byte-range locking for NLM, and loopback
    /// ephemeral ports for every program. The export <c>/denied</c> is refused by the mount authorization.
    /// </summary>
    internal sealed class V3ComplianceServer : IAsyncDisposable
    {
        /// <summary>Path of the writable export.</summary>
        internal const string ExportPath = "/export";

        /// <summary>Path of the second writable export.</summary>
        internal const string OtherExportPath = "/other";

        /// <summary>Path of the read-only export.</summary>
        internal const string ReadOnlyExportPath = "/ro";

        /// <summary>An export the mount authorization denies, so MNT of it is MNT3ERR_ACCES.</summary>
        internal const string DeniedExportPath = "/denied";

        /// <summary>An export with <c>AllowAuthNoneMount</c>, present only on servers started with <c>withAnonymousExport</c>.</summary>
        internal const string AnonymousExportPath = "/anon";

        private readonly OpenNfsServerApplication _Application;

        private V3ComplianceServer(OpenNfsServerApplication application, string rootDirectory)
        {
            _Application = application;
            RootDirectory = rootDirectory;
        }

        /// <summary>Gets the temporary root directory.</summary>
        internal string RootDirectory { get; }

        /// <summary>Gets the source directory of <see cref="ExportPath"/>.</summary>
        internal string ExportDirectory => Path.Combine(RootDirectory, "export");

        /// <summary>Gets the source directory of <see cref="OtherExportPath"/>.</summary>
        internal string OtherDirectory => Path.Combine(RootDirectory, "other");

        /// <summary>Gets the source directory of <see cref="ReadOnlyExportPath"/>.</summary>
        internal string ReadOnlyDirectory => Path.Combine(RootDirectory, "ro");

        /// <summary>Gets the MOUNT port.</summary>
        internal int MountPort => _Application.MountPort;

        /// <summary>Gets the NFSv3 port.</summary>
        internal int NfsPort => _Application.NfsPort;

        /// <summary>Gets the NLM port.</summary>
        internal int NlmPort => _Application.NlmPort;

        /// <summary>Gets the NSM port.</summary>
        internal int NsmPort => _Application.NsmPort;

        /// <summary>
        /// Starts a server.
        /// </summary>
        /// <param name="withLocking">Whether the host provides byte-range locking (NLM answers NLM4_DENIED_NOLOCKS or similar without it).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="withAnonymousExport">Whether to add <see cref="AnonymousExportPath"/>, which admits AUTH_NONE MNT.</param>
        /// <returns>The running server.</returns>
        internal static async Task<V3ComplianceServer> StartAsync(bool withLocking, CancellationToken cancellationToken, bool withAnonymousExport = false)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "onfs-comp-v3", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "export"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "other"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "ro"));
            Directory.CreateDirectory(Path.Combine(rootDirectory, "denied"));
            File.WriteAllText(Path.Combine(rootDirectory, "ro", "ro.txt"), "read-only");

            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("onfs-comp-v3")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport(ExportPath, Path.Combine(rootDirectory, "export"))
                .AddExport(OtherExportPath, Path.Combine(rootDirectory, "other"))
                .AddExport(ReadOnlyExportPath, Path.Combine(rootDirectory, "ro"), readOnly: true)
                .AddExport(DeniedExportPath, Path.Combine(rootDirectory, "denied"))
                .UseMountAuthorization(new StaticMountAuthorization(
                    new Dictionary<string, NfsMountAccessDisposition>(StringComparer.Ordinal)
                    {
                        [DeniedExportPath] = NfsMountAccessDisposition.Deny,
                    }));
            if (withLocking)
            {
                builder.UseLocking(new V3ComplianceLocking());
            }

            if (withAnonymousExport)
            {
                Directory.CreateDirectory(Path.Combine(rootDirectory, "anon"));
                builder.AddExport(new OpenNfsExportDefinition(AnonymousExportPath, Path.Combine(rootDirectory, "anon")) { AllowAuthNoneMount = true });
            }

            OpenNfsServerApplication application = builder.BuildApplication(new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "127.0.0.1",
                MountPort = 0,
                NfsPort = 0,
                NlmPort = 0,
                NsmPort = 0,
                EnableNfs40 = false,
            });

            try
            {
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await application.DisposeAsync().ConfigureAwait(false);
                EphemeralOpenNfsServer.DeleteDirectory(rootDirectory);
                throw;
            }

            return new V3ComplianceServer(application, rootDirectory);
        }

        /// <summary>
        /// Mounts an export over MOUNT v3 and returns its root filehandle.
        /// </summary>
        /// <param name="exportPath">Export path.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The root filehandle.</returns>
        /// <exception cref="InvalidOperationException">The mount failed.</exception>
        internal async Task<byte[]> MountAsync(string exportPath, CancellationToken cancellationToken)
        {
            await using V3ComplianceConnection mount = await V3ComplianceConnection.ConnectAsync(
                MountPort,
                (uint)MOUNT_PROGRAM_Program.Program,
                (uint)MOUNT_PROGRAM_Program.Version_MOUNT_V3,
                cancellationToken).ConfigureAwait(false);
            mountres3 result = await mount.CallAsync(
                (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_MNT,
                new dirpath { Value = exportPath },
                static (value, writer) => value.WriteTo(writer),
                mountres3.ReadFrom,
                "MNT " + exportPath,
                cancellationToken).ConfigureAwait(false);
            if (result.fhs_status != mountstat3.MNT3_OK || result.mountinfo?.fhandle?.Value is null)
            {
                throw new InvalidOperationException("MNT " + exportPath + " failed with " + result.fhs_status + ".");
            }

            return result.mountinfo.fhandle.Value;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await _Application.DisposeAsync().ConfigureAwait(false);
            EphemeralOpenNfsServer.DeleteDirectory(RootDirectory);
        }
    }
}
