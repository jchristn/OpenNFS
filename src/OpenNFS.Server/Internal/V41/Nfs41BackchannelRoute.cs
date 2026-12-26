namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// A session and one of the connections bound to its backchannel (RFC 8881 Section 2.10.3.1).
    /// </summary>
    internal sealed class Nfs41BackchannelRoute
    {
        internal Nfs41BackchannelRoute(Nfs41SessionRecord session, string connectionId)
        {
            Session = session;
            ConnectionId = connectionId;
        }

        internal Nfs41SessionRecord Session { get; }

        internal string ConnectionId { get; }
    }
}
