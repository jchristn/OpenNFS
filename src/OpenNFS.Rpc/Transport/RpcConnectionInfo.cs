namespace OpenNFS.Rpc.Transport
{
    using System.Net;
    using System.Security.Cryptography.X509Certificates;

    /// <summary>
    /// Describes the network connection or datagram exchange an inbound ONC RPC call arrived on.
    /// Server hosts attach one to each <see cref="RpcMessages.RpcMessageEnvelope"/> they receive so that higher layers
    /// can build caller context without access to the socket.
    /// </summary>
    /// <remarks>Instances are immutable and safe to share across threads.</remarks>
    public sealed class RpcConnectionInfo
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcConnectionInfo"/> class.
        /// </summary>
        /// <param name="protocol">Underlying transport protocol.</param>
        /// <param name="remoteEndPoint">Remote (client) endpoint, or <c>null</c> when the transport does not report one.</param>
        /// <param name="localEndPoint">Local (server) endpoint, or <c>null</c> when the transport does not report one.</param>
        /// <param name="isTls">
        /// Whether the connection is protected by RPC-with-TLS (RFC 9289).
        /// Default value: <c>false</c>.
        /// </param>
        /// <param name="clientCertificate">
        /// Client certificate presented during the TLS handshake, or <c>null</c> when none was presented or TLS is not in use.
        /// Default value: <c>null</c>.
        /// </param>
        public RpcConnectionInfo(
            RpcTransportProtocol protocol,
            IPEndPoint? remoteEndPoint,
            IPEndPoint? localEndPoint,
            bool isTls = false,
            X509Certificate2? clientCertificate = null)
        {
            Protocol = protocol;
            RemoteEndPoint = remoteEndPoint;
            LocalEndPoint = localEndPoint;
            IsTls = isTls;
            ClientCertificate = clientCertificate;
        }

        /// <summary>
        /// Gets the underlying transport protocol.
        /// </summary>
        public RpcTransportProtocol Protocol { get; }

        /// <summary>
        /// Gets the remote (client) endpoint, or <c>null</c> when the transport does not report one.
        /// </summary>
        public IPEndPoint? RemoteEndPoint { get; }

        /// <summary>
        /// Gets the local (server) endpoint, or <c>null</c> when the transport does not report one.
        /// </summary>
        public IPEndPoint? LocalEndPoint { get; }

        /// <summary>
        /// Gets a value indicating whether the connection is protected by RPC-with-TLS (RFC 9289).
        /// </summary>
        public bool IsTls { get; }

        /// <summary>
        /// Gets the client certificate presented during the TLS handshake, or <c>null</c> when none was presented or TLS is not in use.
        /// </summary>
        public X509Certificate2? ClientCertificate { get; }
    }
}
