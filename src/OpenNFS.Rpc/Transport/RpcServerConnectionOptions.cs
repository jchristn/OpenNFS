namespace OpenNFS.Rpc.Transport
{
    using System;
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
            RpcConnectionGate? connectionGate = null)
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
        }

        internal RpcConnectionGate? ConnectionGate { get; }

        internal string ListenerName { get; }

        internal RpcTlsServerOptions? Tls { get; }

        internal bool RequireTls { get; }

        internal RpcTransportOptions TransportOptions { get; }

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
            int minimumRecordLength)
        {
            RpcServerLimits resolved = limits ?? new RpcServerLimits();
            return new RpcServerConnectionOptions(
                listenerName,
                tls,
                requireTls,
                resolved.CreateTransportOptions(minimumIdleTimeout, minimumRecordLength),
                connectionGate);
        }
    }
}
