namespace OpenNFS.Rpc.RpcMessages
{
    using System;
    using OpenNFS.Rpc.Generated;

    /// <summary>
    /// The "send nothing" result a request handler returns when the protocol requires the call to be dropped without any
    /// reply, for example a replayed RPCSEC_GSS request (RFC 2203 Section 5.3.3.1) or an integrity or privacy reply the
    /// mechanism could not protect (RFC 2203 Section 5.3.3.4.1 and Section 5.3.3.4.4). The connection loop compares by
    /// reference and writes nothing for it.
    /// </summary>
    internal static class RpcNoReply
    {
        /// <summary>
        /// Gets the sentinel envelope. It is never encoded.
        /// </summary>
        internal static RpcMessageEnvelope Instance { get; } = new RpcMessageEnvelope(new rpc_msg { xid = 0U });

        /// <summary>
        /// Reports whether <paramref name="reply"/> is the sentinel.
        /// </summary>
        /// <param name="reply">The handler's result.</param>
        /// <returns><c>true</c> when nothing must be sent.</returns>
        internal static bool IsNoReply(RpcMessageEnvelope? reply)
        {
            return ReferenceEquals(reply, Instance);
        }
    }
}
