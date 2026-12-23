namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// What the server knows about a session's backchannel (RFC 8881 Sections 2.10.3.1 and 18.46.3).
    /// </summary>
    internal enum Nfs41BackchannelState
    {
        /// <summary>No callback has completed on the backchannel since it was bound.</summary>
        Unknown = 0,

        /// <summary>The last callback got a reply.</summary>
        Up = 1,

        /// <summary>The last callback failed; SEQUENCE reports SEQ4_STATUS_CB_PATH_DOWN.</summary>
        Down = 2,
    }
}
