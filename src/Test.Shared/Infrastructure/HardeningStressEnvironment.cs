namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Settings shared by the Docker stress cases: whether they can run, how long each workload runs
    /// (<c>OPENNFS_STRESS_SECONDS</c>), the host ports they may use, and the client image they run in. Every
    /// container and image these cases create is named <c>onfs-hard-stress-...</c>.
    /// </summary>
    internal static class HardeningStressEnvironment
    {
        internal const string SecondsVariable = "OPENNFS_STRESS_SECONDS";
        internal const string V42Variable = "OPENNFS_STRESS_V42";
        internal const string ClientImage = "onfs-hard-stress-client:local";
        internal const string NamePrefix = "onfs-hard-stress-";
        internal const int DefaultSeconds = 15;
        internal const int MaximumSeconds = 24 * 60 * 60;
        internal const int FirstPort = 46800;
        internal const int LastPort = 46999;
        internal const string ContainerScriptPath = "/opt/onfs/stress.py";

        private static readonly SemaphoreSlim _BuildGate = new SemaphoreSlim(1, 1);
        private static readonly object _PortGate = new object();
        private static bool _ImageBuilt;
        private static int _NextPort = FirstPort;

        /// <summary>Gets an empty string when the cases can run, otherwise the reason they are skipped.</summary>
        internal static string SkipReason => NfsV41DockerEnvironment.SkipReason;

        /// <summary>
        /// Gets an empty string when the vers=4.2 kernel client cases can run, otherwise why they are skipped. The NFSv4.2
        /// listener (<c>Nfs42CompoundExecutor</c>) implements only the session operations, PUTFH, PUTROOTFH, SAVEFH, LOOKUP
        /// and the RFC 7862 operations; everything else an NFSv4.2 client needs from RFC 8881 (RECLAIM_COMPLETE,
        /// SECINFO_NO_NAME, GETATTR, OPEN, READ, WRITE, CLOSE, ...) gets NFS4ERR_NOTSUPP, so a Linux vers=4.2 mount fails
        /// with EREMOTEIO. Set <c>OPENNFS_STRESS_V42=1</c> to run the cases anyway.
        /// </summary>
        internal static string V42SkipReason
        {
            get
            {
                if (SkipReason.Length != 0)
                {
                    return SkipReason;
                }

                return string.Equals(Environment.GetEnvironmentVariable(V42Variable), "1", StringComparison.Ordinal)
                    ? string.Empty
                    : "The NFSv4.2 listener answers RECLAIM_COMPLETE, SECINFO_NO_NAME, GETATTR, OPEN, READ, WRITE and the other RFC 8881 operations with NFS4ERR_NOTSUPP, so a Linux vers=4.2 mount fails (EREMOTEIO); set " + V42Variable + "=1 to run.";
            }
        }

        /// <summary>
        /// Gets the duration of each timed workload: <c>OPENNFS_STRESS_SECONDS</c> when set to a positive integer, otherwise
        /// <see cref="DefaultSeconds"/>.
        /// </summary>
        internal static int Seconds
        {
            get
            {
                string? raw = Environment.GetEnvironmentVariable(SecondsVariable);
                if (!string.IsNullOrWhiteSpace(raw)
                    && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
                    && seconds > 0)
                {
                    return Math.Min(seconds, MaximumSeconds);
                }

                return DefaultSeconds;
            }
        }

        /// <summary>
        /// Gets a deadline for a container that runs a workload of <see cref="Seconds"/>: generous, so a hung mount fails the
        /// case instead of hanging the runner.
        /// </summary>
        internal static TimeSpan WorkloadTimeout => TimeSpan.FromSeconds((Seconds * 3) + 240);

        internal static string ScriptHostPath =>
            Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "linux", "nfs-client-stress", "stress.py");

        /// <summary>
        /// Allocates a free TCP port from this suite's range (46800-46999), round robin so a port a previous case just
        /// released (and that may sit in TIME_WAIT on the Docker side) is not handed out again at once.
        /// </summary>
        internal static int AllocatePort()
        {
            lock (_PortGate)
            {
                int span = LastPort - FirstPort + 1;
                for (int attempt = 0; attempt < span; attempt++)
                {
                    int port = _NextPort;
                    _NextPort = port >= LastPort ? FirstPort : port + 1;
                    if (IsFree(port))
                    {
                        return port;
                    }
                }
            }

            throw new InvalidOperationException("No free TCP port in the stress range " + FirstPort + "-" + LastPort + ".");
        }

        internal static async Task EnsureClientImageAsync(CancellationToken cancellationToken)
        {
            await _BuildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_ImageBuilt)
                {
                    return;
                }

                string contextDirectory = Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "linux", "nfs-client-stress");
                await DockerCli.RunCheckedAsync(
                    new List<string> { "build", "--tag", ClientImage, contextDirectory },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(20)).ConfigureAwait(false);
                _ImageBuilt = true;
            }
            finally
            {
                _BuildGate.Release();
            }
        }

        private static bool IsFree(int port)
        {
            TcpListener? probe = null;
            try
            {
                probe = new TcpListener(IPAddress.Any, port);
                probe.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                probe?.Stop();
            }
        }
    }
}
