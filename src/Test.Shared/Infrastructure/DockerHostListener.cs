namespace Test.Shared.Infrastructure
{
    using System;

    /// <summary>
    /// The listener address for an in-process server that a container reaches as <c>host.docker.internal</c>.
    /// </summary>
    /// <remarks>
    /// Docker Desktop (macOS, Windows) forwards <c>host.docker.internal</c> to the host's loopback interface, so a server on
    /// 127.0.0.1 is reachable and stays private. The Linux Docker engine maps <c>host.docker.internal</c> to the bridge
    /// gateway (<c>--add-host host.docker.internal:host-gateway</c>), which a loopback listener never sees: every
    /// container connection was refused on the GitHub <c>ubuntu-latest</c> runner. On Linux the server therefore listens
    /// on every interface.
    /// </remarks>
    internal static class DockerHostListener
    {
        /// <summary>
        /// Gets the address to listen on: <c>0.0.0.0</c> on Linux, <c>127.0.0.1</c> elsewhere.
        /// </summary>
        internal static string Address => OperatingSystem.IsLinux() ? "0.0.0.0" : "127.0.0.1";
    }
}
