namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Sample.OpenNfsServer as a separate process for the crash cases: fixed ports from the stress range (so a client can
    /// reconnect after a restart), NFSv3, v4.0, v4.1 and v4.2 enabled, and the export directory and filehandle mapping file
    /// kept across restarts. <see cref="KillAsync"/> kills the process as a crash would; <see cref="RestartAsync"/> starts
    /// it again with the same arguments. Disposal kills it and deletes the directory.
    /// </summary>
    internal sealed class HardeningStressSampleServer : IAsyncDisposable
    {
        internal const string ExportPath = "/exports/sample";

        private readonly List<string> _Arguments;
        private SampleOpenNfsServerProcess? _Process;

        private HardeningStressSampleServer(string rootDirectory, int graceSeconds)
        {
            RootDirectory = rootDirectory;
            SourcePath = Path.Combine(rootDirectory, "source");
            MappingPath = Path.Combine(rootDirectory, "state", "handles.json");
            MountPort = HardeningStressEnvironment.AllocatePort();
            NfsV3Port = HardeningStressEnvironment.AllocatePort();
            Nfs40Port = HardeningStressEnvironment.AllocatePort();
            Nfs41Port = HardeningStressEnvironment.AllocatePort();
            Nfs42Port = HardeningStressEnvironment.AllocatePort();
            _Arguments = new List<string>
            {
                "--source-path", SourcePath,
                "--mapping-path", MappingPath,
                "--export-path", ExportPath,
                "--listener-address", "0.0.0.0",
                "--mount-port", MountPort.ToString(CultureInfo.InvariantCulture),
                "--nfs-port", NfsV3Port.ToString(CultureInfo.InvariantCulture),
                "--nfs40-port", Nfs40Port.ToString(CultureInfo.InvariantCulture),
                "--enable-nfs41",
                "--nfs41-port", Nfs41Port.ToString(CultureInfo.InvariantCulture),
                "--nfs41-grace-seconds", graceSeconds.ToString(CultureInfo.InvariantCulture),
                "--enable-nfs42",
                "--nfs42-port", Nfs42Port.ToString(CultureInfo.InvariantCulture),
                "--no-telemetry",
            };
        }

        internal string RootDirectory { get; }

        internal string SourcePath { get; }

        internal string MappingPath { get; }

        internal int MountPort { get; }

        internal int NfsV3Port { get; }

        internal int Nfs40Port { get; }

        internal int Nfs41Port { get; }

        internal int Nfs42Port { get; }

        internal int ProcessId => _Process?.ProcessId ?? 0;

        internal int Starts { get; private set; }

        internal static async Task<HardeningStressSampleServer> StartAsync(string scenario, int graceSeconds, CancellationToken cancellationToken)
        {
            string rootDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningStress", scenario + "." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDirectory);
            HardeningStressSampleServer server = new HardeningStressSampleServer(rootDirectory, graceSeconds);
            try
            {
                await server.RestartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return server;
        }

        internal string MountCommand(string version, string mountPoint)
        {
            string command = HardeningStressServer.MountCommand(version, mountPoint, "host.docker.internal", MountPort, NfsV3Port, Nfs40Port, Nfs41Port, Nfs42Port);
            return version == "3" ? command.Replace(":" + HardeningStressServer.ExportPath + " ", ":" + ExportPath + " ", StringComparison.Ordinal) : command;
        }

        /// <summary>Kills the running server process at once, without letting it flush or close anything.</summary>
        internal async Task KillAsync()
        {
            if (_Process is not null)
            {
                await _Process.KillAsync().ConfigureAwait(false);
                await _Process.DisposeAsync().ConfigureAwait(false);
                _Process = null;
            }
        }

        /// <summary>Starts the server again (after <see cref="KillAsync"/>) on the same ports with the same state files.</summary>
        internal async Task RestartAsync(CancellationToken cancellationToken)
        {
            await KillAsync().ConfigureAwait(false);
            Exception? last = null;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    _Process = await SampleOpenNfsServerProcess.StartWithArgumentsAsync(_Arguments, cancellationToken).ConfigureAwait(false);
                    Starts++;
                    return;
                }
                catch (InvalidOperationException exception)
                {
                    // A port can stay bound for a moment after the killed process is reaped; retry briefly.
                    last = exception;
                    await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException("Sample.OpenNfsServer did not restart on its fixed ports.", last);
        }

        public async ValueTask DisposeAsync()
        {
            await KillAsync().ConfigureAwait(false);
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
}
