namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Probes whether the Docker host kernel can run the Linux NFS client's RPC-with-TLS path: the kernel needs
    /// <c>CONFIG_NET_HANDSHAKE</c> (the handshake upcall to tlshd) and <c>CONFIG_TLS</c> (kernel TLS, which tlshd installs on
    /// the socket after the handshake). The probe reads <c>/proc/config.gz</c> from a short-lived container named with the
    /// <c>onfs-tls-</c> prefix.
    /// </summary>
    internal sealed class DockerKernelTlsProbe
    {
        private const string ProbeImage = "alpine:3.20";

        private static readonly Lazy<DockerKernelTlsProbe> CurrentValue = new Lazy<DockerKernelTlsProbe>(Create, LazyThreadSafetyMode.ExecutionAndPublication);

        private DockerKernelTlsProbe(bool isSupported, string? skipReason)
        {
            IsSupported = isSupported;
            SkipReason = skipReason;
        }

        internal static DockerKernelTlsProbe Current => CurrentValue.Value;

        internal bool IsSupported { get; }

        internal string? SkipReason { get; }

        private static DockerKernelTlsProbe Create()
        {
            DockerInteropEnvironmentProbe docker = DockerInteropEnvironmentProbe.Current;
            if (!docker.IsAvailable)
            {
                return new DockerKernelTlsProbe(false, docker.SkipReason);
            }

            string containerName = DockerTransportClient.ContainerPrefix + "kernel-probe-" + Guid.NewGuid().ToString("N");
            try
            {
                DockerCommandResult result = DockerCli.RunAsync(
                    new List<string>
                    {
                        "run",
                        "--name",
                        containerName,
                        ProbeImage,
                        "sh",
                        "-c",
                        "uname -r; if [ -r /proc/config.gz ]; then zcat /proc/config.gz | grep -E '^CONFIG_TLS=|^# CONFIG_TLS is not set|^CONFIG_NET_HANDSHAKE=|^# CONFIG_NET_HANDSHAKE is not set'; else echo NO_PROC_CONFIG; fi",
                    },
                    CancellationToken.None,
                    TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                if (result.ExitCode != 0)
                {
                    return new DockerKernelTlsProbe(false, "Could not probe the Docker host kernel for kTLS: " + result.StandardError.Trim());
                }

                return Interpret(result.StandardOutput);
            }
            catch (Exception exception)
            {
                return new DockerKernelTlsProbe(false, "Could not probe the Docker host kernel for kTLS: " + exception.Message);
            }
            finally
            {
                DockerContainerCleanup.RemoveAsync(containerName).GetAwaiter().GetResult();
            }
        }

        private static DockerKernelTlsProbe Interpret(string output)
        {
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string kernel = lines.Length > 0 ? lines[0] : "unknown";
            if (output.Contains("NO_PROC_CONFIG", StringComparison.Ordinal))
            {
                return new DockerKernelTlsProbe(false, "The Docker host kernel " + kernel + " does not expose /proc/config.gz, so kernel TLS (CONFIG_TLS) and the handshake upcall (CONFIG_NET_HANDSHAKE) cannot be confirmed.");
            }

            bool handshake = output.Contains("CONFIG_NET_HANDSHAKE=y", StringComparison.Ordinal);
            bool ktls = output.Contains("CONFIG_TLS=y", StringComparison.Ordinal) || output.Contains("CONFIG_TLS=m", StringComparison.Ordinal);
            if (handshake && ktls)
            {
                return new DockerKernelTlsProbe(true, null);
            }

            return new DockerKernelTlsProbe(
                false,
                "The Docker host kernel " + kernel + " has CONFIG_NET_HANDSHAKE=" + (handshake ? "y" : "not set")
                + " and CONFIG_TLS " + (ktls ? "enabled" : "not set")
                + ". The Linux NFS client needs both for mount -o xprtsec=tls or xprtsec=mtls: the handshake upcall hands the socket to tlshd, "
                + "and tlshd must install kernel TLS on it after the TLS 1.3 handshake. Run this case on a Linux host whose kernel has CONFIG_TLS (for example Fedora 39+, RHEL 9.4+, Ubuntu 24.04+).");
        }
    }
}
