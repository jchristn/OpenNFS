namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.State;
    using OpenNFS.Telemetry;

    /// <summary>
    /// An in-process OpenNFS server for the Docker stress cases: a <see cref="LocalNfsFileSystem"/> over a temporary
    /// directory, persistent filehandles, NFSv3 (with MOUNT), NFSv4.0, NFSv4.1 and NFSv4.2 each on its own port from the
    /// stress range, and its own <see cref="InMemoryNfsStateStore"/> so the case can ask whether any state is left.
    /// Setting <c>OPENNFS_STRESS_TRACE</c> to a file path writes one line per NFSv4 operation (xid, operation, status).
    /// </summary>
    internal sealed class HardeningStressServer : IAsyncDisposable
    {
        internal const string ExportPath = "/export";
        internal const string TraceVariable = "OPENNFS_STRESS_TRACE";
        internal const string MountOptionsVariable = "OPENNFS_STRESS_MOUNT_OPTIONS";

        private readonly int[] _Ports;
        private OpenNfsServerApplication _Application;
        private LocalNfsFileSystem _FileSystem;
        private InMemoryNfsStateStore _StateStore;
        private readonly ActivityListener? _TraceListener;
        private readonly StreamWriter? _TraceWriter;
        private readonly object _TraceGate = new object();

        private HardeningStressServer(
            string rootDirectory,
            StreamWriter? traceWriter)
        {
            RootDirectory = rootDirectory;
            ExportRoot = Path.Combine(rootDirectory, "export");
            _Ports = new int[5];
            for (int index = 0; index < _Ports.Length; index++)
            {
                _Ports[index] = HardeningStressEnvironment.AllocatePort();
            }

            _FileSystem = new LocalNfsFileSystem();
            _StateStore = new InMemoryNfsStateStore();
            _Application = BuildApplication(rootDirectory, ExportRoot, _Ports, _FileSystem, _StateStore);
            _TraceWriter = traceWriter;
            if (traceWriter is not null)
            {
                _TraceListener = new ActivityListener
                {
                    ShouldListenTo = source => string.Equals(source.Name, OpenNfsTelemetryNames.ServerActivitySourceName, StringComparison.Ordinal),
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    ActivityStopped = WriteTrace,
                };
                ActivitySource.AddActivityListener(_TraceListener);
            }
        }

        internal string RootDirectory { get; }

        internal string ExportRoot { get; }

        internal OpenNfsServerApplication Application => _Application;

        internal int MountPort => _Ports[0];

        internal int NfsV3Port => _Ports[1];

        internal int Nfs40Port => _Ports[2];

        internal int Nfs41Port => _Ports[3];

        internal int Nfs42Port => _Ports[4];

        internal int RetainedFileCount => _FileSystem.RetainedFileCount;

        internal static async Task<HardeningStressServer> StartAsync(string scenario, CancellationToken cancellationToken)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningStress", scenario + "." + Guid.NewGuid().ToString("N"));
            string exportRoot = Path.Combine(rootDirectory, "export");
            Directory.CreateDirectory(exportRoot);

            StreamWriter? traceWriter = null;
            string? tracePath = Environment.GetEnvironmentVariable(TraceVariable);
            if (!string.IsNullOrWhiteSpace(tracePath))
            {
                traceWriter = new StreamWriter(new FileStream(tracePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            }

            HardeningStressServer server = new HardeningStressServer(rootDirectory, traceWriter);
            try
            {
                await server._Application.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return server;
        }

        /// <summary>
        /// Emulates a crash and restart in process: the application stops (every listener and connection closes) and a new
        /// one, with a new file system object and an empty state store, starts on the same ports over the same directory and
        /// filehandle mapping file. Every NFSv4 client ID, open, lock and session is gone, as after a real crash.
        /// </summary>
        internal async Task RestartAsync(TimeSpan downtime, CancellationToken cancellationToken)
        {
            await _Application.DisposeAsync().ConfigureAwait(false);
            await Task.Delay(downtime, cancellationToken).ConfigureAwait(false);
            _FileSystem = new LocalNfsFileSystem();
            _StateStore = new InMemoryNfsStateStore();
            _Application = BuildApplication(RootDirectory, ExportRoot, _Ports, _FileSystem, _StateStore);
            await _Application.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Returns the mount command line for the given version (<c>3</c>, <c>4.0</c>, <c>4.1</c>, <c>4.2</c>) onto
        /// <paramref name="mountPoint"/> inside a client container.
        /// </summary>
        internal string MountCommand(string version, string mountPoint)
        {
            return MountCommand(version, mountPoint, "host.docker.internal", MountPort, NfsV3Port, Nfs40Port, Nfs41Port, Nfs42Port);
        }

        /// <summary>
        /// Extra kernel mount options from <c>OPENNFS_STRESS_MOUNT_OPTIONS</c> (for example <c>noresvport</c>), with a
        /// leading comma, or an empty string.
        /// </summary>
        private static string ExtraMountOptions
        {
            get
            {
                string? extra = Environment.GetEnvironmentVariable(MountOptionsVariable);
                if (string.IsNullOrWhiteSpace(extra))
                {
                    return string.Empty;
                }

                foreach (char character in extra)
                {
                    if (!char.IsLetterOrDigit(character) && character != ',' && character != '=' && character != '_' && character != ':' && character != '.')
                    {
                        throw new InvalidOperationException(MountOptionsVariable + " may hold only letters, digits and , = _ : . characters.");
                    }
                }

                return "," + extra.Trim();
            }
        }

        internal static string MountCommand(string version, string mountPoint, string host, int mountPort, int nfsV3Port, int nfs40Port, int nfs41Port, int nfs42Port)
        {
            switch (version)
            {
                case "3":
                    return "mkdir -p " + mountPoint + " && mount -t nfs -o vers=3,proto=tcp,mountproto=tcp,nolock,hard,timeo=100" + ExtraMountOptions + ",port="
                        + nfsV3Port.ToString(CultureInfo.InvariantCulture) + ",mountport=" + mountPort.ToString(CultureInfo.InvariantCulture)
                        + " " + host + ":" + ExportPath + " " + mountPoint;
                case "4.0":
                    return "mkdir -p " + mountPoint + " && mount -t nfs4 -o vers=4.0,hard,timeo=100" + ExtraMountOptions + ",port=" + nfs40Port.ToString(CultureInfo.InvariantCulture)
                        + " " + host + ":/ " + mountPoint;
                case "4.1":
                    return "mkdir -p " + mountPoint + " && mount -t nfs4 -o vers=4.1,hard,timeo=100" + ExtraMountOptions + ",port=" + nfs41Port.ToString(CultureInfo.InvariantCulture)
                        + " " + host + ":/ " + mountPoint;
                case "4.2":
                    return "mkdir -p " + mountPoint + " && mount -t nfs4 -o vers=4.2,hard,timeo=100" + ExtraMountOptions + ",port=" + nfs42Port.ToString(CultureInfo.InvariantCulture)
                        + " " + host + ":/ " + mountPoint;
                default:
                    throw new ArgumentOutOfRangeException(nameof(version), version, "Expected 3, 4.0, 4.1 or 4.2.");
            }
        }

        /// <summary>
        /// Lists every file under the export root (and the retained-file names beside it) for which the state store still
        /// holds open, lock or delegation state.
        /// </summary>
        internal async Task<IReadOnlyList<string>> FindPathsWithStateAsync(CancellationToken cancellationToken)
        {
            List<string> withState = new List<string>();
            List<string> candidates = new List<string> { ExportRoot };
            foreach (string entry in Directory.EnumerateFileSystemEntries(ExportRoot, "*", SearchOption.AllDirectories))
            {
                candidates.Add(entry);
            }

            foreach (string entry in Directory.EnumerateFileSystemEntries(RootDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                candidates.Add(entry);
            }

            for (int index = 0; index < candidates.Count; index++)
            {
                if (await _StateStore.HasStateForSourcePathAsync(candidates[index], cancellationToken).ConfigureAwait(false))
                {
                    withState.Add(candidates[index]);
                }
            }

            return withState;
        }

        private static OpenNfsServerApplication BuildApplication(
            string rootDirectory,
            string exportRoot,
            int[] ports,
            LocalNfsFileSystem fileSystem,
            InMemoryNfsStateStore stateStore)
        {
            return new OpenNfsServerBuilder()
                .WithServerName("onfs-hard-stress")
                .UseFileSystem(fileSystem)
                .UseAttributeMutation(fileSystem)
                .UseStateSettings(new NfsStateSettings { Store = stateStore })
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(rootDirectory, "handles.json")))
                .AddExport(ExportPath, exportRoot)
                .BuildApplication(new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = "0.0.0.0",
                    EnableNfsV3 = true,
                    EnableNfs40 = true,
                    EnableNfs41 = true,
                    EnableNfs42 = true,
                    MountPort = ports[0],
                    NfsPort = ports[1],
                    Nfs40Port = ports[2],
                    Nfs41Port = ports[3],
                    Nfs42Port = ports[4],
                    NlmPort = 0,
                    NsmPort = 0,
                });
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _Application.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _TraceListener?.Dispose();
                lock (_TraceGate)
                {
                    _TraceWriter?.Dispose();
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
            }
        }

        private void WriteTrace(Activity activity)
        {
            if (!activity.OperationName.StartsWith("nfs4 ", StringComparison.Ordinal))
            {
                return;
            }

            string xid = string.Empty;
            string minor = activity.GetTagItem("nfs.minor_version")?.ToString() ?? string.Empty;
            Activity? parent = activity.Parent;
            while (parent is not null)
            {
                object? value = parent.GetTagItem(OpenNfsTelemetryNames.AttributeRpcXid);
                if (value is not null)
                {
                    xid = value.ToString() ?? string.Empty;
                    break;
                }

                parent = parent.Parent;
            }

            string line = activity.StartTimeUtc.ToString("HH:mm:ss.ffffff", CultureInfo.InvariantCulture)
                + " xid=" + xid
                + " minor=" + minor
                + " " + activity.OperationName
                + " status=" + (activity.GetTagItem(OpenNfsTelemetryNames.AttributeStatus)?.ToString() ?? "?");
            lock (_TraceGate)
            {
                _TraceWriter?.WriteLine(line);
            }
        }
    }
}
