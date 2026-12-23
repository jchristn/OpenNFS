namespace OpenNFS.Server.Internal
{
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;

    /// <summary>
    /// Refuses an RPCSEC_GSS call that reaches a procedure dispatcher without having gone through the connection-level
    /// RPCSEC_GSS filter, so a dispatcher never serves a GSS credential whose header checksum and sequence number nobody
    /// verified (RFC 2203 Section 5.3.3.1). Every listener the server starts runs the filter; this guards other entry points.
    /// </summary>
    internal static class NfsRpcSecGssGuard
    {
        /// <summary>
        /// Returns the rejection for an unauthenticated RPCSEC_GSS call, or <c>null</c> when the call may be dispatched.
        /// </summary>
        /// <param name="request">The call.</param>
        /// <returns><c>AUTH_ERROR</c> / <c>AUTH_TOOWEAK</c> (RFC 5531 Section 9), or <c>null</c>.</returns>
        internal static RpcMessageEnvelope? RejectUnauthenticated(RpcMessageEnvelope request)
        {
            if (request.Header.body?.cbody?.cred?.flavor != auth_flavor.RPCSEC_GSS || RpcSecGssCallScope.Current is not null)
            {
                return null;
            }

            return RpcMessageFactory.CreateRejectedReply(
                xid: request.Header.xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: auth_stat.AUTH_TOOWEAK);
        }
    }
}
