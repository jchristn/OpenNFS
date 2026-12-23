namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// Where an NFSv4.2 wire test reaches the server: the dedicated NFSv4.2 listener or the single NFS port.
    /// </summary>
    internal enum HardeningV42Target
    {
        /// <summary>Separate NFSv4.1 and NFSv4.2 listeners (OpenNfsServerApplicationOptions.Nfs41Port and Nfs42Port).</summary>
        DedicatedPorts,

        /// <summary>Every enabled NFS version on one listener (OpenNfsServerApplicationOptions.UseSingleNfsPort).</summary>
        SinglePort,
    }
}
