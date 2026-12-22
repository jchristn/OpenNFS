namespace Test.Shared.Infrastructure
{
    using System;

    /// <summary>
    /// Where an NFSv4.1 interop container should find its server: a host name as seen from inside the
    /// container, a TCP port, an NFSv4 path, and optionally a Docker network to join instead of reaching the
    /// Docker host through <c>host.docker.internal</c>.
    /// </summary>
    internal sealed class NfsV41DockerTarget
    {
        internal NfsV41DockerTarget(string serverHost, int serverPort, string exportPath, string? networkName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(serverHost);
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            if (serverPort < 1 || serverPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(serverPort), serverPort, "The server port must be between 1 and 65535.");
            }

            ServerHost = serverHost;
            ServerPort = serverPort;
            ExportPath = exportPath;
            NetworkName = networkName;
        }

        internal string ServerHost { get; }

        internal int ServerPort { get; }

        internal string ExportPath { get; }

        internal string? NetworkName { get; }

        internal static NfsV41DockerTarget ForDockerHost(int serverPort, string exportPath)
        {
            return new NfsV41DockerTarget("host.docker.internal", serverPort, exportPath, networkName: null);
        }

        internal string ToPynfsUrl()
        {
            string path = ExportPath.StartsWith("/", StringComparison.Ordinal) ? ExportPath : "/" + ExportPath;
            return "nfs://" + ServerHost + ":" + ServerPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + path;
        }
    }
}
