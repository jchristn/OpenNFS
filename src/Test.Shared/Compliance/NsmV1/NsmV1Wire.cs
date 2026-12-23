namespace Test.Shared.Compliance
{
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// Connections for the NSM v1 compliance cases (X/Open XNFS Chapter 11).
    /// </summary>
    internal static class NsmV1Wire
    {
        /// <summary>
        /// Connects to the NSM v1 listener of a server.
        /// </summary>
        /// <param name="server">Server.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The connection.</returns>
        internal static Task<V3ComplianceConnection> ConnectAsync(V3ComplianceServer server, CancellationToken cancellationToken)
        {
            return V3ComplianceConnection.ConnectAsync(server.NsmPort, (uint)SM_PROG_Program.Program, (uint)SM_PROG_Program.Version_SM_VERS, cancellationToken);
        }
    }
}
