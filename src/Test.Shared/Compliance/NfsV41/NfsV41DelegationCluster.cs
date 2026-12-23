namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Two NFSv4.1 server instances with delegations enabled that export the same directory and share one
    /// <see cref="InMemoryNfsStateStore"/> and filehandle secret.
    /// </summary>
    internal sealed class NfsV41DelegationCluster : IAsyncDisposable
    {
        private static readonly byte[] _HandleSecret = Encoding.ASCII.GetBytes("onfs-deleg-cluster-handle-secret");

        private readonly List<Nfs41BackchannelTestClient> _Clients = new List<Nfs41BackchannelTestClient>();

        private NfsV41DelegationCluster(string root, OpenNfsServer firstServer, Nfs41WireTestServer first, Nfs41WireTestServer second)
        {
            Root = root;
            FirstServer = firstServer;
            First = first;
            Second = second;
        }

        internal string Root { get; }

        internal OpenNfsServer FirstServer { get; }

        internal Nfs41WireTestServer First { get; }

        internal Nfs41WireTestServer Second { get; }

        internal static NfsV41DelegationCluster Start()
        {
            string root = Path.Combine(Path.GetTempPath(), "onfs-deleg-cluster-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "file.txt"), NfsV41DelegationFixture.FileContent);
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            OpenNfsServer firstServer = CreateServer(root, store, "deleg-node-1");
            return new NfsV41DelegationCluster(root, firstServer, Nfs41WireTestServer.Start(firstServer, TimeSpan.FromSeconds(90)), Nfs41WireTestServer.Start(CreateServer(root, store, "deleg-node-2"), TimeSpan.FromSeconds(90)));
        }

        internal async Task<Nfs41BackchannelTestClient> ClientAsync(Nfs41WireTestServer node, string name, CancellationToken cancellationToken)
        {
            Nfs41BackchannelTestClient client = await Nfs41BackchannelTestClient.ConnectAsync(node.Port, cancellationToken).ConfigureAwait(false);
            _Clients.Add(client);
            await client.EstablishAsync("onfs-deleg-cluster-" + name + "-" + Guid.NewGuid().ToString("N"), true, true, cancellationToken).ConfigureAwait(false);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (Nfs41BackchannelTestClient client in _Clients)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }

            await First.DisposeAsync().ConfigureAwait(false);
            await Second.DisposeAsync().ConfigureAwait(false);
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // A file still in use; the temporary directory is cleaned later.
            }
            catch (UnauthorizedAccessException)
            {
                // As above.
            }
        }

        private static OpenNfsServer CreateServer(string root, InMemoryNfsStateStore store, string instanceId)
        {
            return new OpenNfsServerBuilder()
                .WithServerName("onfs-deleg-cluster")
                .UseLocalFileSystem()
                .AddExport("/export", root)
                .UseStateSettings(new NfsStateSettings { Store = store, InstanceId = instanceId })
                .UseFileHandleSecret(_HandleSecret)
                .UseDelegationSettings(new NfsDelegationSettings { Enabled = true, CallbackTimeout = TimeSpan.FromSeconds(2) })
                .Build();
        }
    }
}
