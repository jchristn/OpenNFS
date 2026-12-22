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
            RpcTransportOptions transportOptions)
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
        }

        internal string ListenerName { get; }

        internal RpcTlsServerOptions? Tls { get; }

        internal bool RequireTls { get; }

        internal RpcTransportOptions TransportOptions { get; }

        internal static RpcTransportOptions CreateDefaultTransportOptions()
        {
            return new RpcTransportOptions(
                timeouts: new RpcTransportTimeouts(
                    readTimeout: TimeSpan.FromSeconds(60),
                    writeTimeout: TimeSpan.FromSeconds(60)));
        }
    }
}
