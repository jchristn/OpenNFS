namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-process NFSv4.1 wire server over a temporary export with the given <see cref="NfsStateLimits"/>.
    /// </summary>
    internal sealed class HardeningLimitsV41Fixture : IAsyncDisposable
    {
        private readonly string _RootDirectory;

        private HardeningLimitsV41Fixture(Nfs41WireTestServer server, string rootDirectory, string exportDirectory)
        {
            Server = server;
            _RootDirectory = rootDirectory;
            ExportDirectory = exportDirectory;
        }

        internal Nfs41WireTestServer Server { get; }

        internal string ExportDirectory { get; }

        internal static HardeningLimitsV41Fixture Start(NfsStateLimits limits)
        {
            ArgumentNullException.ThrowIfNull(limits);
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningLimits", Guid.NewGuid().ToString("N"));
            string exportDirectory = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportDirectory);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("opennfs-hardening-limits")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport("/export", exportDirectory)
                .UseStateSettings(new NfsStateSettings { Limits = limits })
                .Build();
            try
            {
                return new HardeningLimitsV41Fixture(Nfs41WireTestServer.Start(server), rootDirectory, exportDirectory);
            }
            catch
            {
                Directory.Delete(rootDirectory, recursive: true);
                throw;
            }
        }

        internal async Task<Nfs41WireTestClient> ConnectAsync(string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(Server.Port, cancellationToken).ConfigureAwait(false);
            try
            {
                await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        internal static async Task<COMPOUND4res> OpenAsync(Nfs41WireTestClient client, string name, byte owner, bool create, CancellationToken cancellationToken)
        {
            return await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, new byte[] { owner }, create, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
        }

        internal static stateid4 OpenStateId(COMPOUND4res result)
        {
            return result.resarray![2].opopen!.resok4!.stateid!;
        }

        internal static byte[] OpenHandle(COMPOUND4res result)
        {
            return result.resarray![3].opgetfh!.resok4!.@object!.Value!;
        }

        public async ValueTask DisposeAsync()
        {
            await Server.DisposeAsync().ConfigureAwait(false);
            try
            {
                Directory.Delete(_RootDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
