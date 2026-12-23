namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;
    using V40 = OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// One server with delegations enabled behind an NFSv4.0 listener and an NFSv4.1 listener, exporting a temporary
    /// directory with <c>file.txt</c> at <c>/</c>.
    /// </summary>
    internal sealed class NfsV41DelegationTwoListeners : IAsyncDisposable
    {
        private readonly List<Nfs41BackchannelTestClient> _Clients = new List<Nfs41BackchannelTestClient>();

        private NfsV41DelegationTwoListeners(string root, OpenNfsServer server, OpenNfsTcpNfs40ServerHost v40, Nfs41WireTestServer v41)
        {
            Root = root;
            Server = server;
            V40Host = v40;
            V41Host = v41;
        }

        internal string Root { get; }

        internal OpenNfsServer Server { get; }

        internal OpenNfsTcpNfs40ServerHost V40Host { get; }

        internal Nfs41WireTestServer V41Host { get; }

        internal static NfsV41DelegationTwoListeners Start()
        {
            string root = Path.Combine(Path.GetTempPath(), "onfs-deleg-cross-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "file.txt"), NfsV41DelegationFixture.FileContent);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("onfs-deleg-cross")
                .UseLocalFileSystem()
                .AddExport("/", root)
                .UseDelegationSettings(new NfsDelegationSettings { Enabled = true, CallbackTimeout = TimeSpan.FromSeconds(2) })
                .Build();
            OpenNfsTcpNfs40ServerHost v40 = OpenNfsTcpNfs40ServerHost.Start(server, "127.0.0.1", 0);
            Nfs41WireTestServer v41 = Nfs41WireTestServer.Start(server, TimeSpan.FromSeconds(90));
            return new NfsV41DelegationTwoListeners(root, server, v40, v41);
        }

        internal async Task<Nfs40ComplianceClient> V40ClientAsync(string name, V40.cb_client4 callback, CancellationToken cancellationToken)
        {
            Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(V40Host.NfsPort, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("onfs-deleg-cross-v40-" + name + "-" + Guid.NewGuid().ToString("N"), callback, cancellationToken).ConfigureAwait(false);
            await Server.RunDelegationPassAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        internal async Task<Nfs41BackchannelTestClient> V41ClientAsync(string name, CancellationToken cancellationToken)
        {
            Nfs41BackchannelTestClient client = await Nfs41BackchannelTestClient.ConnectAsync(V41Host.Port, cancellationToken).ConfigureAwait(false);
            _Clients.Add(client);
            await client.EstablishAsync("onfs-deleg-cross-v41-" + name + "-" + Guid.NewGuid().ToString("N"), true, true, cancellationToken).ConfigureAwait(false);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (Nfs41BackchannelTestClient client in _Clients)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }

            await V41Host.DisposeAsync().ConfigureAwait(false);
            await V40Host.DisposeAsync().ConfigureAwait(false);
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
    }
}
