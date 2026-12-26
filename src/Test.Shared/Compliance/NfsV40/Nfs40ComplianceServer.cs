namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An NFSv4.0 server for the compliance cases: <see cref="OpenNFS.Server.FileSystems.LocalNfsFileSystem"/> over a
    /// temporary directory with a read-write export <c>/rw</c> and a read-only export <c>/ro</c>, served over loopback TCP
    /// by the library's NFSv4.0 COMPOUND service with a test clock, so lease expiry and grace can be driven.
    /// </summary>
    internal sealed class Nfs40ComplianceServer : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly List<Task> _Connections = new List<Task>();
        private readonly object _Sync = new object();
        private readonly Task _AcceptLoop;

        private Nfs40ComplianceServer(string rootDirectory, OpenNfsServer server, Nfs40CompoundService service, MutableClock clock, TimeSpan lease)
        {
            RootDirectory = rootDirectory;
            Server = server;
            Service = service;
            Clock = clock;
            Lease = lease;
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _AcceptLoop = AcceptLoopAsync();
        }

        /// <summary>Gets the temporary directory holding both exports.</summary>
        internal string RootDirectory { get; }

        /// <summary>Gets the directory behind the read-write export <c>/rw</c>.</summary>
        internal string ReadWriteDirectory => Path.Combine(RootDirectory, "rw");

        /// <summary>Gets the directory behind the read-only export <c>/ro</c>.</summary>
        internal string ReadOnlyDirectory => Path.Combine(RootDirectory, "ro");

        /// <summary>Gets the server surface.</summary>
        internal OpenNfsServer Server { get; }

        /// <summary>Gets the NFSv4.0 COMPOUND service (for grace and recovery control).</summary>
        internal Nfs40CompoundService Service { get; }

        /// <summary>Gets the clock the service reads.</summary>
        internal MutableClock Clock { get; }

        /// <summary>The content of <c>file.txt</c> in the root export, which also holds the empty directory <c>sub</c>.</summary>
        internal const string FileContent = "hello compliance";

        /// <summary>Gets the delegation host of <see cref="StartWithReadDelegation"/>, or null.</summary>
        internal TestNfsDelegations? ReadDelegations { get; private set; }

        /// <summary>Gets the lease period.</summary>
        internal TimeSpan Lease { get; }

        /// <summary>Gets the loopback TCP port.</summary>
        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        /// <summary>
        /// Starts a server.
        /// </summary>
        /// <param name="delegations">Optional delegation capability for the host; null grants no delegations.</param>
        /// <param name="lease">Lease period; null is 5 minutes, the server default that lease_time reports.</param>
        /// <param name="grace">Grace period after <see cref="Nfs40CompoundService.SimulateRecovery"/>; null is 30 seconds.</param>
        /// <returns>The started server.</returns>
        internal static Nfs40ComplianceServer Start(INfsDelegations? delegations = null, TimeSpan? lease = null, TimeSpan? grace = null)
        {
            return Start(_ => delegations, lease, grace);
        }

        /// <summary>
        /// Starts a server whose host grants a read delegation on <c>file.txt</c> through <see cref="TestNfsDelegations"/>.
        /// </summary>
        /// <param name="delegations">The delegation host, for inspecting recalls and returns.</param>
        /// <returns>The started server.</returns>
        internal static Nfs40ComplianceServer StartWithReadDelegation(out TestNfsDelegations delegations)
        {
            TestNfsDelegations? created = null;
            Nfs40ComplianceServer server = Start(
                readWriteDirectory =>
                {
                    created = new TestNfsDelegations(new Dictionary<string, OpenNFS.Server.Delegations.NfsDelegationKind>(StringComparer.Ordinal)
                    {
                        [Path.Combine(readWriteDirectory, "file.txt")] = OpenNFS.Server.Delegations.NfsDelegationKind.Read,
                    });
                    return created;
                },
                null,
                null);
            delegations = created!;
            server.ReadDelegations = created;
            return server;
        }

        /// <summary>
        /// Starts a server with delegations enabled through <see cref="OpenNFS.Server.Delegations.NfsDelegationSettings"/>
        /// and no delegation host.
        /// </summary>
        /// <param name="settings">The delegation settings.</param>
        /// <param name="lease">Lease period; null is 5 minutes.</param>
        /// <param name="grace">Grace period after recovery; null is 30 seconds.</param>
        /// <returns>The started server.</returns>
        internal static Nfs40ComplianceServer StartWithDelegations(OpenNFS.Server.Delegations.NfsDelegationSettings settings, TimeSpan? lease = null, TimeSpan? grace = null)
        {
            return Start(_ => null, lease, grace, settings);
        }

        private static Nfs40ComplianceServer Start(Func<string, INfsDelegations?> delegationsFactory, TimeSpan? lease, TimeSpan? grace)
        {
            return Start(delegationsFactory, lease, grace, null);
        }

        private static Nfs40ComplianceServer Start(Func<string, INfsDelegations?> delegationsFactory, TimeSpan? lease, TimeSpan? grace, OpenNFS.Server.Delegations.NfsDelegationSettings? delegationSettings)
        {
            string root = Path.Combine(Path.GetTempPath(), "onfs-comp-v40-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "rw"));
            Directory.CreateDirectory(Path.Combine(root, "ro"));
            File.WriteAllText(Path.Combine(root, "ro", "readme.txt"), "read-only");
            Directory.CreateDirectory(Path.Combine(root, "rw", "sub"));
            File.WriteAllText(Path.Combine(root, "rw", "file.txt"), FileContent);
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("onfs-comp-v40")
                .UseLocalFileSystem()
                .AddExport("/", Path.Combine(root, "rw"))
                .AddExport("/ro", Path.Combine(root, "ro"), readOnly: true);
            INfsDelegations? delegations = delegationsFactory(Path.Combine(root, "rw"));
            if (delegations is not null)
            {
                builder.UseDelegations(delegations);
            }

            if (delegationSettings is not null)
            {
                builder.UseDelegationSettings(delegationSettings);
            }

            OpenNfsServer server = builder.Build();
            MutableClock clock = new MutableClock(DateTimeOffset.UtcNow);
            TimeSpan leaseTime = lease ?? TimeSpan.FromMinutes(5);
            Nfs40CompoundService service = new Nfs40CompoundService(server, leaseTime, grace ?? TimeSpan.FromSeconds(30), clock.UtcNow);
            return new Nfs40ComplianceServer(root, server, service, clock, leaseTime);
        }

        /// <summary>Gets the host path of a file below the read-write export.</summary>
        /// <param name="relativePath">Path below the root export <c>/</c>, with '/' separators.</param>
        /// <returns>The host path.</returns>
        internal string HostPath(string relativePath)
        {
            return Path.Combine(ReadWriteDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>Gets the filehandle of the root of the read-only export <c>/ro</c>.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The filehandle bytes.</returns>
        internal async Task<byte[]> GetReadOnlyRootHandleAsync(CancellationToken cancellationToken)
        {
            NfsFileHandle handle = await Server.CreateFileHandleAsync(new NfsFileHandleTarget("/ro", ReadOnlyDirectory), cancellationToken).ConfigureAwait(false);
            return handle.ToArray();
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            _Listener.Stop();
            try
            {
                await _AcceptLoop.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            Task[] connections;
            lock (_Sync)
            {
                connections = _Connections.ToArray();
            }

            try
            {
                await Task.WhenAll(connections).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            try
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            _Stop.Dispose();
        }

        private async Task AcceptLoopAsync()
        {
            while (!_Stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _Listener.AcceptTcpClientAsync(_Stop.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }

                lock (_Sync)
                {
                    _Connections.Add(ServeAsync(client));
                }
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                RpcTcpTransport transport = new RpcTcpTransport(
                    stream,
                    new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(20))));
                try
                {
                    while (!_Stop.IsCancellationRequested)
                    {
                        RpcMessageEnvelope received = await transport.ReceiveAsync(_Stop.Token).ConfigureAwait(false);

                        // The connection the call arrived on, as the server's own TCP transport reports it: the duplicate
                        // request cache keys on the client endpoint.
                        RpcMessageEnvelope request = new RpcMessageEnvelope(
                            received.Header,
                            received.ProcedurePayload,
                            received.RequesterIdentity,
                            received.Connection ?? new RpcConnectionInfo(
                                RpcTransportProtocol.Tcp,
                                client.Client.RemoteEndPoint as IPEndPoint,
                                client.Client.LocalEndPoint as IPEndPoint));
                        RpcMessageEnvelope reply = await Service.DispatchAsync(request, _Stop.Token).ConfigureAwait(false);
                        await transport.SendAsync(reply, _Stop.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
