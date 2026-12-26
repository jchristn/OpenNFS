namespace OpenNFS.Rpc.Transport
{
    using System;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport.Tls;

    /// <summary>
    /// Per-listener settings for <see cref="RpcTcpServerConnection"/>.
    /// </summary>
    internal sealed class RpcServerConnectionOptions
    {
        internal RpcServerConnectionOptions(
            string listenerName,
            RpcTlsServerOptions? tls,
            bool requireTls,
            RpcTransportOptions transportOptions,
            RpcConnectionGate? connectionGate = null,
            RpcSecGssServerFilter? rpcSecGss = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(listenerName);
            ArgumentNullException.ThrowIfNull(transportOptions);
            if (requireTls && tls is null)
            {
                throw new ArgumentException("A listener that requires RPC-with-TLS needs TLS server options.", nameof(requireTls));
            }

            ListenerName = listenerName;
            Tls = tls;
            RequireTls = requireTls;
            TransportOptions = transportOptions;
            ConnectionGate = connectionGate;
            RpcSecGss = rpcSecGss;
        }

        internal RpcConnectionGate? ConnectionGate { get; }

        internal string ListenerName { get; }

        /// <summary>
        /// Gets the RPCSEC_GSS filter every call of the connection goes through (RFC 2203), or <c>null</c> to hand calls to
        /// the handler as they arrive.
        /// </summary>
        internal RpcSecGssServerFilter? RpcSecGss { get; }

        internal RpcTlsServerOptions? Tls { get; }

        internal bool RequireTls { get; }

        internal RpcTransportOptions TransportOptions { get; }

        /// <summary>
        /// Gets the settings for reading PROXY protocol headers, or <c>null</c> when the listener reads none.
        /// </summary>
        internal RpcProxyProtocolOptions? ProxyProtocol { get; init; }

        internal static RpcTransportOptions CreateDefaultTransportOptions()
        {
            return new RpcServerLimits().CreateTransportOptions(TimeSpan.Zero, 0);
        }

        internal static RpcServerConnectionOptions Create(
            string listenerName,
            RpcTlsServerOptions? tls,
            bool requireTls,
            RpcServerLimits? limits,
            RpcConnectionGate? connectionGate,
            TimeSpan minimumIdleTimeout,
            int minimumRecordLength,
            RpcSecGssServerFilter? rpcSecGss = null,
            RpcProxyProtocolOptions? proxyProtocol = null)
        {
            RpcServerLimits resolved = limits ?? new RpcServerLimits();
            return new RpcServerConnectionOptions(
                listenerName,
                tls,
                requireTls,
                resolved.CreateTransportOptions(minimumIdleTimeout, minimumRecordLength),
                connectionGate,
                rpcSecGss)
            {
                ProxyProtocol = proxyProtocol,
            };
        }
    }
}
