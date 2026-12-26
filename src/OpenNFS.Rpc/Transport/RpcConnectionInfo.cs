namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Net;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;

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
            Security = isTls
                ? new RpcTransportSecurity(true, System.Security.Authentication.SslProtocols.None, null, null, clientCertificate, null)
                : RpcTransportSecurity.Cleartext;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcConnectionInfo"/> class from the outcome of an RPC-with-TLS
        /// (RFC 9289) negotiation. <see cref="IsTls"/> and <see cref="ClientCertificate"/> are taken from
        /// <paramref name="security"/>.
        /// </summary>
        /// <param name="protocol">Underlying transport protocol.</param>
        /// <param name="remoteEndPoint">Remote (client) endpoint, or <c>null</c> when the transport does not report one.</param>
        /// <param name="localEndPoint">Local (server) endpoint, or <c>null</c> when the transport does not report one.</param>
        /// <param name="security">The transport security of the connection; <see cref="RpcTransportSecurity.Cleartext"/> when not upgraded.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="security"/> is null.</exception>
        public RpcConnectionInfo(
            RpcTransportProtocol protocol,
            IPEndPoint? remoteEndPoint,
            IPEndPoint? localEndPoint,
            RpcTransportSecurity security)
        {
            ArgumentNullException.ThrowIfNull(security);
            Protocol = protocol;
            RemoteEndPoint = remoteEndPoint;
            LocalEndPoint = localEndPoint;
            IsTls = security.IsTlsProtected;
            ClientCertificate = security.ClientCertificate;
            Security = security;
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

        /// <summary>
        /// Gets the full RPC-with-TLS handshake outcome of the connection (protocol version, cipher suite, ALPN, client and
        /// server certificates). Never null; <see cref="RpcTransportSecurity.Cleartext"/> for connections that did not upgrade.
        /// Instances built with the <c>isTls</c> constructor carry only <see cref="RpcTransportSecurity.IsTlsProtected"/> and the
        /// client certificate.
        /// </summary>
        public RpcTransportSecurity Security { get; }

        /// <summary>
        /// Gets the export the client most recently named on this connection through MOUNT MNT, SECINFO or
        /// SECINFO_NO_NAME, or null. The server records it so an RPCSEC_GSS context created afterwards on the same
        /// connection can have its Kerberos service keys chosen per export. Thread safe.
        /// </summary>
        internal string? SecurityExportHint
        {
            get => Volatile.Read(ref _SecurityExportHint);
        }

        /// <summary>
        /// Records the export the client named on this connection (see <see cref="SecurityExportHint"/>).
        /// </summary>
        /// <param name="exportPath">The export path; null or empty is ignored.</param>
        internal void NoteSecurityExport(string? exportPath)
        {
            if (!string.IsNullOrEmpty(exportPath))
            {
                Volatile.Write(ref _SecurityExportHint, exportPath);
            }
        }

        private string? _SecurityExportHint;
    }
}
