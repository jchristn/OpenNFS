namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System.Threading;

    /// <summary>
    /// Carries the authenticated RPCSEC_GSS DATA call to the procedure dispatchers running beneath the connection-level
    /// RPCSEC_GSS filter, so they can build the caller context (principal and service) without the filter knowing each
    /// program. The value flows with the asynchronous call and is cleared when the filter's call returns.
    /// </summary>
    internal static class RpcSecGssCallScope
    {
        private static readonly AsyncLocal<RpcSecGssAuthenticatedCall?> _Current = new AsyncLocal<RpcSecGssAuthenticatedCall?>();

        /// <summary>
        /// Gets or sets the authenticated call being dispatched, or <c>null</c> when the call is not an RPCSEC_GSS DATA call.
        /// </summary>
        internal static RpcSecGssAuthenticatedCall? Current
        {
            get
            {
                return _Current.Value;
            }

            set
            {
                _Current.Value = value;
            }
        }
    }
}
