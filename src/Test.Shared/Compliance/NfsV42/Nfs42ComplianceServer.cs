namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-process <see cref="OpenNfsServerApplication"/> with the NFSv4.2 listener (and the NFSv4.1 listener, used only
    /// to obtain filehandles with GETFH, which the NFSv4.2 listener does not offer) over a temporary directory exported as
    /// <c>/</c>. With capabilities it uses <see cref="Nfs42ComplianceHost"/> for INfsSparse and INfsCopyClone.
    /// </summary>
    internal sealed class Nfs42ComplianceServer : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;

        private Nfs42ComplianceServer(OpenNfsServerApplication application, string rootDirectory, string exportDirectory, Nfs42ComplianceHost? host)
        {
            _Application = application;
            RootDirectory = rootDirectory;
            ExportDirectory = exportDirectory;
            Host = host;
        }

        /// <summary>Gets the temporary root, removed on dispose.</summary>
        internal string RootDirectory { get; }

        /// <summary>Gets the exported directory.</summary>
        internal string ExportDirectory { get; }

        /// <summary>Gets the capability host, or null when the server runs without INfsSparse and INfsCopyClone.</summary>
        internal Nfs42ComplianceHost? Host { get; }

        /// <summary>Gets the NFSv4.2 listener port.</summary>
        internal int Nfs42Port => _Application.Nfs42Port;

        /// <summary>Gets the NFSv4.1 listener port.</summary>
        internal int Nfs41Port => _Application.Nfs41Port;

        /// <summary>
        /// Starts a server.
        /// </summary>
        /// <param name="withCapabilities">True to give the server INfsSparse and INfsCopyClone.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The started server.</returns>
        internal static async Task<Nfs42ComplianceServer> StartAsync(bool withCapabilities, CancellationToken cancellationToken)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.ComplianceV42", Guid.NewGuid().ToString("N"));
            string exportDirectory = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportDirectory);
            Nfs42ComplianceHost? host = withCapabilities ? new Nfs42ComplianceHost() : null;
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("onfs-comp-v42")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/", exportDirectory);
            if (host is not null)
            {
                builder = builder.UseSparseFiles(host).UseCopyClone(host);
            }

            OpenNfsServerApplication application = builder.BuildApplication(new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "127.0.0.1",
                EnableNfsV3 = false,
                EnableNfs40 = false,
                EnableNfs41 = true,
                EnableNfs42 = true,
                MountPort = 0,
                NfsPort = 0,
                Nfs40Port = 0,
                Nfs41Port = 0,
                Nfs42Port = 0,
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

            return new Nfs42ComplianceServer(application, rootDirectory, exportDirectory, host);
        }

        /// <summary>
        /// Writes a file under the export.
        /// </summary>
        /// <param name="name">File name.</param>
        /// <param name="content">Content.</param>
        /// <returns>The host path.</returns>
        internal string WriteFile(string name, string content)
        {
            string path = Path.Combine(ExportDirectory, name);
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
            return path;
        }

        /// <summary>
        /// Creates a directory under the export.
        /// </summary>
        /// <param name="name">Directory name.</param>
        /// <returns>The host path.</returns>
        internal string CreateDirectory(string name)
        {
            string path = Path.Combine(ExportDirectory, name);
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>
        /// Gets the filehandle of an export entry (or of the root for an empty name) through NFSv4.1 GETFH.
        /// </summary>
        /// <param name="name">Entry name directly under the export, or empty for the root.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The handle bytes.</returns>
        /// <exception cref="InvalidOperationException">The lookup failed.</exception>
        internal async Task<byte[]> GetHandleAsync(string name, CancellationToken cancellationToken)
        {
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(Nfs41Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("onfs-comp-v42-handles-" + Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = name.Length == 0
                ? await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh()).ConfigureAwait(false)
                : await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(name), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            if (result.status != nfsstat4.NFS4_OK || result.resarray is null)
            {
                throw new InvalidOperationException("NFSv4.1 GETFH of '" + name + "' failed with " + result.status + ".");
            }

            return result.resarray[result.resarray.Length - 1].opgetfh!.resok4!.@object!.Value!;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await _Application.DisposeAsync().ConfigureAwait(false);
            EphemeralOpenNfsServer.DeleteDirectory(RootDirectory);
        }
    }
}
