namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;

    /// <summary>
    /// Decides whether the NFSv4.1 Docker interop cases can run (Docker present, Linux containers, and
    /// privileged containers allowed) and picks the NFSv4.1 listener port from the range reserved for them.
    /// </summary>
    internal static class NfsV41DockerEnvironment
    {
        internal const int FirstListenerPort = 21100;
        internal const int LastListenerPort = 21149;
        internal const string SkipVariable = "OPENNFS_SKIP_PRIVILEGED_INTEROP";

        private static readonly Lazy<string> _SkipReason = new Lazy<string>(ComputeSkipReason, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>Gets an empty string when the cases can run, otherwise the reason they are skipped.</summary>
        internal static string SkipReason => _SkipReason.Value;

        internal static bool IsAvailable => SkipReason.Length == 0;

        internal static int AllocateListenerPort()
        {
            for (int port = FirstListenerPort; port <= LastListenerPort; port++)
            {
                TcpListener? probe = null;
                try
                {
                    probe = new TcpListener(IPAddress.Loopback, port);
                    probe.Start();
                    return port;
                }
                catch (SocketException)
                {
                }
                finally
                {
                    probe?.Stop();
                }
            }

            throw new InvalidOperationException(
                "No free TCP port in the NFSv4.1 interop range " + FirstListenerPort + "-" + LastListenerPort + ".");
        }

        private static string ComputeSkipReason()
        {
            if (string.Equals(Environment.GetEnvironmentVariable(SkipVariable), "1", StringComparison.Ordinal))
            {
                return SkipVariable + "=1 is set; privileged Docker interop cases are disabled.";
            }

            DockerInteropEnvironmentProbe probe = DockerInteropEnvironmentProbe.Current;
            if (!probe.IsAvailable)
            {
                return probe.SkipReason ?? "Docker is unavailable.";
            }

            try
            {
                DockerCommandResult info = DockerCli.RunAsync(
                    new List<string> { "info", "--format", "{{json .SecurityOptions}}" },
                    CancellationToken.None,
                    timeout: TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                if (info.ExitCode == 0 && info.StandardOutput.Contains("rootless", StringComparison.OrdinalIgnoreCase))
                {
                    return "Docker runs rootless, so privileged containers cannot mount NFS; the Linux kernel client and pynfs interop cases need a rootful Docker daemon.";
                }
            }
            catch (Exception exception)
            {
                return "Could not query the Docker daemon security options: " + exception.Message;
            }

            return string.Empty;
        }
    }
}
