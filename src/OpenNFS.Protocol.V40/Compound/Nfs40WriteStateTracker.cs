namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Runtime.CompilerServices;
    using OpenNFS.Server;

    internal sealed class Nfs40WriteStateTracker
    {
        private static readonly ConditionalWeakTable<OpenNfsServer, Nfs40WriteStateTracker> StateByServer =
            new ConditionalWeakTable<OpenNfsServer, Nfs40WriteStateTracker>();

        private readonly OpenNfsServerSettings _Settings;

        private Nfs40WriteStateTracker(OpenNfsServerSettings settings)
        {
            _Settings = settings;
        }

        internal static Nfs40WriteStateTracker ForServer(OpenNfsServer server)
        {
            ArgumentNullException.ThrowIfNull(server);
            return StateByServer.GetValue(server, static key => new Nfs40WriteStateTracker(key.Settings));
        }

        internal byte[] GetWriteVerifierBytes()
        {
            // One verifier for v3, v4.0, and v4.1 and later, supplied by the host (RFC 1813 Section 3.3.7; RFC 8881 Section 18.32.3).
            return _Settings.GetWriteVerifierBytes();
        }
    }
}
