namespace Test.Shared.Compliance
{
    using System;
    using System.Globalization;

    /// <summary>
    /// Linux kernel NFS mount options for the conformance runs.
    /// </summary>
    internal static class ConformanceMountOptions
    {
        /// <summary>
        /// Builds the options for a version. NFSv3 mounts use <c>nolock</c>: the kernel's lockd finds the server's NLM
        /// through rpcbind on port 111 of the server host, which the Docker host does not offer, so cthon04 lock tests
        /// on NFSv3 exercise the client's local locks only. Mounts are soft with a 60 second timeout so a wedged server
        /// fails a test instead of hanging the container.
        /// </summary>
        /// <param name="protocol">NFS version.</param>
        /// <param name="nfsPort">NFS port; 0 leaves the port to the client (2049).</param>
        /// <param name="mountPort">MOUNT port for NFSv3; 0 leaves it to rpcbind.</param>
        /// <returns>The options.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The protocol is not an NFS version.</exception>
        internal static string Build(ComplianceProtocol protocol, int nfsPort, int mountPort)
        {
            string version;
            switch (protocol)
            {
                case ComplianceProtocol.NfsV3: version = "3"; break;
                case ComplianceProtocol.NfsV40: version = "4.0"; break;
                case ComplianceProtocol.NfsV41: version = "4.1"; break;
                case ComplianceProtocol.NfsV42: version = "4.2"; break;
                default: throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Not an NFS version.");
            }

            string options = "vers=" + version + ",proto=tcp,soft,timeo=600,retrans=2";
            if (nfsPort > 0)
            {
                options += ",port=" + nfsPort.ToString(CultureInfo.InvariantCulture);
            }

            if (protocol == ComplianceProtocol.NfsV3)
            {
                options += ",mountproto=tcp,nolock";
                if (mountPort > 0)
                {
                    options += ",mountport=" + mountPort.ToString(CultureInfo.InvariantCulture);
                }
            }

            return options;
        }
    }
}
