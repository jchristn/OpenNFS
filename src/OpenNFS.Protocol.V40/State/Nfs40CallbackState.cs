namespace OpenNFS.Protocol.V40.State
{
    /// <summary>
    /// What the server knows about an NFSv4.0 client's callback path (RFC 7530 Section 10.2).
    /// </summary>
    internal enum Nfs40CallbackState
    {
        /// <summary>No CB_NULL probe has completed since the callback was set.</summary>
        Unknown = 0,

        /// <summary>The last callback got a reply.</summary>
        Up = 1,

        /// <summary>The last callback failed (no connection, no reply, or an RPC error).</summary>
        Down = 2,
    }
}
