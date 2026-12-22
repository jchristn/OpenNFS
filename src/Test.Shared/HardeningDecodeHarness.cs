namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Mount;
    using OpenNFS.Protocol.V3.Nlm;
    using OpenNFS.Protocol.V3.Nsm;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Server.Internal.V42;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// In-process server for the decode-hardening suites: one in-memory export and every request handler a host builds
    /// (NFSv3, MOUNT, NLM, NSM, portmapper and rpcbind, NFSv4.0, NFSv4.1, NFSv4.2), called the way the shared connection loop
    /// calls them, each under a per-call timeout so a hang fails the case instead of the run.
    /// </summary>
    internal sealed class HardeningDecodeHarness : IAsyncDisposable
    {
        internal const string ExportRoot = @"C:\exports";

        internal const string ConnectionIdentity = "127.0.0.1:46600";

        internal static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

        private readonly Nfs41RequestHandlerHost _Nfs41Host;
        private readonly string? _ScratchDirectory;
        private uint _NextXid = 0x48440000U;

        private HardeningDecodeHarness(
            string? scratchDirectory,
            OpenNfsServer server,
            byte[] rootHandle,
            byte[] fileHandle,
            Nfs41RequestHandlerHost nfs41Host,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> nfs42)
        {
            _ScratchDirectory = scratchDirectory;
            Server = server;
            RootHandle = rootHandle;
            FileHandle = fileHandle;
            _Nfs41Host = nfs41Host;
            Nfs41 = nfs41Host.Handler;
            Nfs42 = nfs42;
            NsmRecoveryCoordinator recovery = new NsmRecoveryCoordinator();
            Nfs3ProcedureDispatcher nfs3 = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
            MountV3Service mount = new MountV3Service(server);
            NlmV4Service nlm = new NlmV4Service(server, recoveryCoordinator: recovery);
            NsmService nsm = new NsmService(recovery);
            NfsV3 = nfs3.DispatchAsync;
            Mount = mount.DispatchAsync;
            Nlm = nlm.DispatchAsync;
            Nsm = nsm.DispatchAsync;
            Nfs40 = OpenNfsTcpNfs40ServerHost.CreateRequestHandler(server);
            RpcBind = new RpcBindService();
        }

        internal OpenNfsServer Server { get; }

        internal byte[] RootHandle { get; }

        internal string ExportSource => _ScratchDirectory is null ? ExportRoot : Path.Combine(_ScratchDirectory, "x");

        internal byte[] FileHandle { get; }

        internal Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> NfsV3 { get; }

        internal Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> Mount { get; }

        internal Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> Nlm { get; }

        internal Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> Nsm { get; }

        internal Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> Nfs40 { get; }

        internal Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> Nfs41 { get; }

        internal Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> Nfs42 { get; }

        internal RpcBindService RpcBind { get; }

        internal static Task<HardeningDecodeHarness> CreateAsync(CancellationToken cancellationToken)
        {
            return CreateAsync(false, cancellationToken);
        }

        /// <summary>
        /// Builds the harness over the in-memory file system, or with <paramref name="localFileSystem"/> over a
        /// <see cref="LocalNfsFileSystem"/> export in a scratch directory, so host file-system exceptions surface too.
        /// </summary>
        internal static async Task<HardeningDecodeHarness> CreateAsync(bool localFileSystem, CancellationToken cancellationToken)
        {
            string? scratch = null;
            string exportSource = ExportRoot;
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder();
            if (localFileSystem)
            {
                scratch = DurableFileHandleCases.CreateScratchDirectory();
                exportSource = Path.Combine(scratch, "x");
                Directory.CreateDirectory(Path.Combine(exportSource, "dir"));
                File.WriteAllText(Path.Combine(exportSource, "hello.txt"), "hello, hardening");
                File.WriteAllBytes(Path.Combine(exportSource, "dir", "inner.txt"), new byte[4096]);
                LocalNfsFileSystem local = new LocalNfsFileSystem();
                builder.UseFileSystem(local).UseAttributeMutation(local);
            }
            else
            {
                builder.UseFileSystem(new DictionaryNfsFileSystem(
                    new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                    {
                        [ExportRoot] = NfsPathKind.Directory,
                        [ExportRoot + @"\hello.txt"] = NfsPathKind.File,
                        [ExportRoot + @"\dir"] = NfsPathKind.Directory,
                        [ExportRoot + @"\dir\inner.txt"] = NfsPathKind.File,
                    },
                    new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
                    {
                        [ExportRoot + @"\hello.txt"] = Encoding.ASCII.GetBytes("hello, hardening"),
                        [ExportRoot + @"\dir\inner.txt"] = new byte[4096],
                    }));
            }

            OpenNfsServer server = builder
                .AddExport("/", exportSource)
                .Build();
            string helloSource = localFileSystem ? Path.Combine(exportSource, "hello.txt") : ExportRoot + @"\hello.txt";
            NfsFileHandle root = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", exportSource), cancellationToken).ConfigureAwait(false);
            NfsFileHandle file = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/hello.txt", helloSource), cancellationToken).ConfigureAwait(false);

            Nfs41SessionOperationProcessor sessions = NfsV41SuiteSupport.CreateProcessorWithScope("hardening-decode");
            Nfs41ServerOptions options = OpenNfsTcpNfs41ServerHost.CreateOptions(
                sessions.Configuration,
                TimeSpan.FromSeconds(90),
                TimeSpan.Zero,
                "localdomain",
                "OpenNFS hardening",
                1024 * 1024,
                1024 * 1024);
            Nfs41RequestHandlerHost nfs41Host = OpenNfsTcpNfs41ServerHost.StartRequestHandler(server, options, null);
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> nfs42 =
                OpenNfsTcpNfs42ServerHost.CreateRequestHandler(server, NfsV41SuiteSupport.CreateProcessorWithScope("hardening-decode-42"));
            return new HardeningDecodeHarness(scratch, server, root.ToArray(), file.ToArray(), nfs41Host, nfs42);
        }

        internal static async Task<RpcMessageEnvelope> CallAsync(
            Func<CancellationToken, Task<RpcMessageEnvelope>> dispatch,
            string context,
            CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(CallTimeout);
            Task<RpcMessageEnvelope> call;
            try
            {
                call = Task.Run(() => dispatch(timeout.Token), CancellationToken.None);
                return await call.WaitAsync(CallTimeout + TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                throw new InvalidOperationException("The handler did not reply within " + CallTimeout + " (hang): " + context, exception);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException("The handler did not reply within " + CallTimeout + " (hang): " + context, exception);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The shared connection loop turns any exception that escapes a handler into SYSTEM_ERR; for an argument
                // that could not be decoded that is a bug (RFC 5531 Section 9 GARBAGE_ARGS, RFC 8881 15.1.1.1 NFS4ERR_BADXDR).
                throw new InvalidOperationException(
                    "The handler threw " + exception.GetType().Name + " (the connection loop would answer SYSTEM_ERR): " + exception.Message + " | " + context
                    + " | at " + TopFrames(exception),
                    exception);
            }
        }

        private static string TopFrames(Exception exception)
        {
            string trace = exception.StackTrace ?? string.Empty;
            string[] lines = trace.Split('\n');
            return string.Join(" <- ", lines, 0, Math.Min(lines.Length, 6)).Replace("\r", string.Empty, StringComparison.Ordinal);
        }

        internal static accept_stat? GetAcceptStatus(RpcMessageEnvelope reply)
        {
            return reply.Header.body?.rbody?.areply?.reply_data?.stat;
        }

        internal static string Describe(RpcMessageEnvelope reply)
        {
            rpc_msg_body? body = reply.Header.body;
            if (body?.rbody?.stat == reply_stat.MSG_DENIED)
            {
                rejected_reply? rejected = body.rbody.rreply;
                return "MSG_DENIED " + rejected?.stat + " " + rejected?.stat_value;
            }

            return "MSG_ACCEPTED " + GetAcceptStatus(reply);
        }

        internal uint NextXid()
        {
            return Interlocked.Increment(ref _NextXid);
        }

        internal RpcMessageEnvelope CreateCall(uint program, uint version, uint procedure, ReadOnlyMemory<byte> payload)
        {
            return CreateCall(program, version, procedure, payload, CreateAuthSys());
        }

        internal RpcMessageEnvelope CreateCall(uint program, uint version, uint procedure, ReadOnlyMemory<byte> payload, opaque_auth credential)
        {
            return RpcMessageFactory.CreateCall(
                xid: NextXid(),
                program: program,
                version: version,
                procedure: procedure,
                credential: credential,
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }

        internal static opaque_auth CreateAuthSys()
        {
            return RpcAuthenticationCodec.CreateSystem(new authsys_parms
            {
                stamp = 1U,
                machinename = "hardening",
                uid = 0U,
                gid = 0U,
                gids = Array.Empty<uint>(),
            });
        }

        public async ValueTask DisposeAsync()
        {
            await _Nfs41Host.DisposeAsync().ConfigureAwait(false);
            if (_ScratchDirectory is not null)
            {
                DurableFileHandleCases.DeleteScratchDirectory(_ScratchDirectory);
            }
        }
    }
}
