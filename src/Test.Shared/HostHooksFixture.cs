namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using V40 = OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// One <see cref="HookedLocalFileSystem"/> behind NFSv3 and NFSv4.0, with a file, a directory and a symbolic link.
    /// </summary>
    internal sealed class HostHooksFixture : IAsyncDisposable
    {
        private static int _NextXid = 0x7B000000;

        private HostHooksFixture(string root, HookedLocalFileSystem fileSystem, OpenNfsServer server)
        {
            Root = root;
            FileSystem = fileSystem;
            Server = server;
            Dispatcher = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
            Service = new Nfs40CompoundService(server);
        }

        internal string Root { get; }

        internal HookedLocalFileSystem FileSystem { get; }

        internal OpenNfsServer Server { get; }

        internal Nfs3ProcedureDispatcher Dispatcher { get; }

        internal Nfs40CompoundService Service { get; }

        internal NfsFileHandle Directory { get; private set; } = null!;

        internal NfsFileHandle File { get; private set; } = null!;

        internal NfsFileHandle Link { get; private set; } = null!;

        internal static async Task<HostHooksFixture> CreateAsync(CancellationToken cancellationToken, Action<OpenNfsServerBuilder>? configure = null)
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenNFS.HostHooks", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Path.Combine(root, "dir"));
            await System.IO.File.WriteAllTextAsync(Path.Combine(root, "file.txt"), "content", cancellationToken).ConfigureAwait(false);
            await System.IO.File.WriteAllTextAsync(Path.Combine(root, "other.txt"), "other", cancellationToken).ConfigureAwait(false);
            System.IO.File.CreateSymbolicLink(Path.Combine(root, "link"), "file.txt");
            HookedLocalFileSystem fileSystem = new HookedLocalFileSystem();
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .UseAttributeMutation(fileSystem)
                .UseStateSettings(new NfsStateSettings { GracePeriod = TimeSpan.FromSeconds(30) })
                .AddExport("/", root);
            configure?.Invoke(builder);
            OpenNfsServer server = builder.Build();
            HostHooksFixture fixture = new HostHooksFixture(root, fileSystem, server);
            fixture.Directory = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", root), cancellationToken).ConfigureAwait(false);
            fixture.File = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", Path.Combine(root, "file.txt")), cancellationToken).ConfigureAwait(false);
            fixture.Link = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", Path.Combine(root, "link")), cancellationToken).ConfigureAwait(false);
            return fixture;
        }

        internal static uint NextXid()
        {
            return (uint)Interlocked.Increment(ref _NextXid);
        }

        internal Task<RpcMessageEnvelope> CallV3Async(uint xid, uint procedure, byte[] payload, CancellationToken cancellationToken)
        {
            return Dispatcher.DispatchAsync(NfsV3FoundationSuiteSupport.CreateCall(xid, procedure, payload), cancellationToken);
        }

        internal async Task<V40.COMPOUND4res> CallV40Async(CancellationToken cancellationToken, params V40.nfs_argop4[] operations)
        {
            return NfsV40SuiteSupport.ReadCompoundReply(
                await Service.DispatchAsync(NfsV40SuiteSupport.CreateCompoundCall(NextXid(), "hooks", 0U, operations), cancellationToken).ConfigureAwait(false));
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            System.IO.Directory.Delete(Root, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
