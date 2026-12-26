namespace Test.Shared.Compliance
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An NFSv4.0 server with delegations enabled for the pynfs delegation run: the export and handles of
    /// <see cref="ConformanceOpenNfsServer"/>, but a short lease, and a pynfs <c>--serverhelper</c> endpoint.
    /// pynfs DELEG2, DELEG3a to DELEG3e and others wait for the server to revoke an unreturned delegation, which RFC 7530
    /// 10.4.6 allows no sooner than one lease after the recall; with the default 5 minute lease the run would take hours.
    /// DELEG16 to DELEG20 change a file on the server outside NFS; the helper does that the way a host must, by calling
    /// <see cref="OpenNfsServer.RecallDelegationsAsync"/> until the file is clear and then changing it.
    /// </summary>
    internal sealed class PynfsNfs40DelegationServer : IAsyncDisposable
    {
        private const string ExportPath = "/export";
        private static readonly TimeSpan _RecallWait = TimeSpan.FromMinutes(2);

        private readonly OpenNfsServer _Server;
        private readonly OpenNfsTcpNfs40ServerHost _Host;
        private readonly TcpListener _HelperListener;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly string _RootDirectory;
        private readonly string _ExportRoot;
        private readonly Task _HelperLoop;

        private PynfsNfs40DelegationServer(OpenNfsServer server, OpenNfsTcpNfs40ServerHost host, TcpListener helperListener, string rootDirectory, string exportRoot)
        {
            _Server = server;
            _Host = host;
            _HelperListener = helperListener;
            _RootDirectory = rootDirectory;
            _ExportRoot = exportRoot;
            _HelperLoop = Task.Run(() => AcceptHelperRequestsAsync(_Stop.Token));
        }

        /// <summary>Gets the NFSv4.0 port.</summary>
        internal int NfsPort => _Host.NfsPort;

        /// <summary>Gets the port of the server helper endpoint.</summary>
        internal int HelperPort => ((IPEndPoint)_HelperListener.LocalEndpoint).Port;

        /// <summary>
        /// Starts the server.
        /// </summary>
        /// <param name="lease">The lease clients get.</param>
        /// <param name="helperPort">The port of the server helper endpoint, from <see cref="ConformancePorts"/>.</param>
        /// <returns>The running server.</returns>
        internal static PynfsNfs40DelegationServer Start(TimeSpan lease, int helperPort)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.Conformance", "pynfs-deleg-v40." + Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("onfs-comp-conf")
                .UseLocalFileSystem()
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport(ExportPath, exportRoot)
                .UseDelegationSettings(new NfsDelegationSettings { Enabled = true })
                .Build();
            OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, DockerHostListener.Address, ConformancePorts.Allocate(), lease);
            TcpListener helper = new TcpListener(IPAddress.Parse(DockerHostListener.Address), helperPort);
            helper.Start();
            return new PynfsNfs40DelegationServer(server, host, helper, rootDirectory, exportRoot);
        }

        /// <summary>
        /// Gets the Python source of the helper pynfs runs: it sends its arguments to the endpoint and waits for the
        /// answer. The endpoint's host and port come from <c>ONFS_HELPER_HOST</c> and <c>ONFS_HELPER_PORT</c>.
        /// </summary>
        /// <returns>The script.</returns>
        internal static string CreateHelperScript()
        {
            StringBuilder script = new StringBuilder();
            script.Append("import os, socket, sys\n");
            script.Append("s = socket.create_connection((os.environ['ONFS_HELPER_HOST'], int(os.environ['ONFS_HELPER_PORT'])))\n");
            script.Append("s.sendall((' '.join(sys.argv[1:]) + '\\n').encode())\n");
            script.Append("answer = s.makefile('rb').readline().decode().strip()\n");
            script.Append("print('serverhelper: ' + ' '.join(sys.argv[1:]) + ': ' + answer)\n");
            return script.ToString();
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            _HelperListener.Stop();
            try
            {
                await _HelperLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            await _Host.DisposeAsync().ConfigureAwait(false);
            _Stop.Dispose();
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

        private async Task AcceptHelperRequestsAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _HelperListener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }

                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    using StreamReader reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                    string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    string answer;
                    try
                    {
                        answer = await HandleAsync(line ?? string.Empty, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException || exception is InvalidOperationException || exception is UnauthorizedAccessException || exception is FormatException)
                    {
                        answer = "error " + exception.Message;
                    }

                    byte[] bytes = Encoding.UTF8.GetBytes(answer.Replace('\n', ' ') + "\n");
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private async Task<string> HandleAsync(string line, CancellationToken cancellationToken)
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2)
            {
                return "error no operation";
            }

            switch (words[0])
            {
                case "unlink":
                {
                    string path = Map(words[1]);
                    await RecallUntilClearAsync(path, NfsDelegationRecallReason.Remove, cancellationToken).ConfigureAwait(false);
                    File.Delete(path);
                    return "ok";
                }

                case "rename" when words.Length >= 3:
                {
                    string source = Map(words[1]);
                    string target = Map(words[2]);
                    await RecallUntilClearAsync(source, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
                    if (File.Exists(target))
                    {
                        await RecallUntilClearAsync(target, NfsDelegationRecallReason.Rename, cancellationToken).ConfigureAwait(false);
                    }

                    File.Move(source, target, overwrite: true);
                    return "ok";
                }

                case "link" when words.Length >= 3:
                {
                    string source = Map(words[1]);
                    string target = Map(words[2]);
                    await RecallUntilClearAsync(source, NfsDelegationRecallReason.Link, cancellationToken).ConfigureAwait(false);
                    await RunAsync("ln", source, target, cancellationToken).ConfigureAwait(false);
                    return "ok";
                }

                case "chmod" when words.Length >= 3:
                {
                    string path = Map(words[2]);
                    await RecallUntilClearAsync(path, NfsDelegationRecallReason.SetAttributes, cancellationToken).ConfigureAwait(false);
                    await RunAsync("chmod", words[1], path, cancellationToken).ConfigureAwait(false);
                    return "ok";
                }

                default:
                    return "error unsupported operation " + words[0];
            }
        }

        private async Task RecallUntilClearAsync(string hostPath, NfsDelegationRecallReason reason, CancellationToken cancellationToken)
        {
            NfsFileHandleTarget target = new NfsFileHandleTarget(ExportPath, hostPath);
            Stopwatch elapsed = Stopwatch.StartNew();
            while (true)
            {
                NfsDelegationRecallResult result = await _Server.RecallDelegationsAsync(target, reason, cancellationToken).ConfigureAwait(false);
                if (result.IsClear)
                {
                    return;
                }

                if (elapsed.Elapsed > _RecallWait)
                {
                    throw new InvalidOperationException("The delegations on " + hostPath + " were neither returned nor revoked within " + _RecallWait + ".");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
            }
        }

        private string Map(string nfsPath)
        {
            // pynfs names files by their path from the server's pseudo root: /export/... is below the export root.
            string relative = nfsPath.StartsWith(ExportPath + "/", StringComparison.Ordinal) ? nfsPath.Substring(ExportPath.Length + 1) : nfsPath.TrimStart('/');
            string full = Path.GetFullPath(Path.Combine(_ExportRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(_ExportRoot, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The path " + nfsPath + " is outside the export.");
            }

            return full;
        }

        private static async Task RunAsync(string program, string first, string second, CancellationToken cancellationToken)
        {
            ProcessStartInfo start = new ProcessStartInfo(program)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(first);
            start.ArgumentList.Add(second);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException(program + " did not start.");
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                string error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(program + " failed: " + error);
            }
        }
    }
}
