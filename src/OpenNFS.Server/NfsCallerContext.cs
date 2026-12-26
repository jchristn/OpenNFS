namespace OpenNFS.Server
{
    using System;
    using System.Net;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;

    /// <summary>
    /// Identity and transport context of the protocol caller that caused a host request.
    /// The server builds one per RPC call from the call header and the connection, and attaches it to every request it
    /// passes to <c>INfsFileSystem</c>, the capability interfaces, <c>INfsExportProvider</c>, <c>INfsMountAuthorization</c>,
    /// and <c>IFileHandleProvider</c> while serving that call (see the <c>Caller</c> property on each request type).
    /// Hosts use it for authorization decisions, auditing, and per-tenant routing.
    /// </summary>
    /// <remarks>
    /// Instances are immutable and safe to share across threads.
    /// A request's <c>Caller</c> is <c>null</c> when the request does not come from a protocol call (export validation at
    /// startup, background lease cleanup) or when the protocol path does not yet supply caller information.
    /// </remarks>
    public sealed class NfsCallerContext
    {
        private readonly byte[]? _SessionId;

        /// <summary>
        /// Gets the caller of the request being served on the current asynchronous flow, or <c>null</c> outside a request. For host
        /// code that is not handed a caller, such as an <see cref="State.INfsStateStore"/>. A store call that records the end
        /// of an open or a lock can come from background work (no caller), or be made at the end of another client's request;
        /// its arguments, not this property, say whose state it is.
        /// </summary>
        public static NfsCallerContext? Current => Internal.NfsCallerContextScope.Current;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsCallerContext"/> class.
        /// </summary>
        /// <param name="transport">Transport the call arrived on.</param>
        /// <param name="remoteEndPoint">Remote (client) endpoint, or <c>null</c> when unknown.</param>
        /// <param name="localEndPoint">Local (server) endpoint the call arrived at, or <c>null</c> when unknown.</param>
        /// <param name="authFlavor">ONC RPC authentication flavor of the call credential.</param>
        /// <param name="protocolVersion">
        /// NFS protocol version of the call: <c>3</c> for NFSv3 and its side protocols (MOUNT, NLM), <c>4</c> for NFSv4.
        /// Minimum value: <c>2</c>. Maximum value: <c>4</c>.
        /// </param>
        /// <param name="minorVersion">
        /// NFSv4 minor version of the call. Must be <c>0</c> when <paramref name="protocolVersion"/> is not <c>4</c>.
        /// Minimum value: <c>0</c>.
        /// </param>
        /// <param name="authSys">
        /// <c>AUTH_SYS</c> credentials when <paramref name="authFlavor"/> is <see cref="NfsAuthFlavor.Sys"/> and the credential decoded, otherwise <c>null</c>.
        /// Default value: <c>null</c>.
        /// </param>
        /// <param name="gssPrincipal">
        /// Authenticated RPCSEC_GSS initiator principal (for example <c>alice@EXAMPLE.COM</c>), or <c>null</c> when the call is not an
        /// authenticated RPCSEC_GSS data call. Default value: <c>null</c>.
        /// </param>
        /// <param name="gssService">
        /// RPCSEC_GSS protection service of the call, or <c>null</c> when the call is not an RPCSEC_GSS data call. Default value: <c>null</c>.
        /// </param>
        /// <param name="clientCertificate">
        /// Client certificate presented over RPC-with-TLS, or <c>null</c>. Default value: <c>null</c>.
        /// </param>
        /// <param name="sessionId">
        /// NFSv4.1 or later session ID from the compound's SEQUENCE operation, or <c>null</c> when the call has no session.
        /// When supplied it must be exactly 16 bytes (RFC 8881 <c>sessionid4</c>). Default value: <c>null</c>.
        /// </param>
        /// <param name="clientId">
        /// NFSv4 client ID the call is bound to (the session's client for NFSv4.1 and later), or <c>null</c> when unknown.
        /// Default value: <c>null</c>.
        /// </param>
        /// <param name="cancellationToken">Cancellation token of the protocol call. Default value: <see cref="CancellationToken.None"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="protocolVersion"/> or <paramref name="minorVersion"/> is outside the supported range.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sessionId"/> is supplied and is not 16 bytes long.</exception>
        public NfsCallerContext(
            NfsTransportKind transport,
            IPEndPoint? remoteEndPoint,
            IPEndPoint? localEndPoint,
            NfsAuthFlavor authFlavor,
            int protocolVersion,
            int minorVersion,
            NfsAuthSysCredential? authSys = null,
            string? gssPrincipal = null,
            NfsGssServiceLevel? gssService = null,
            X509Certificate2? clientCertificate = null,
            ReadOnlyMemory<byte>? sessionId = null,
            ulong? clientId = null,
            CancellationToken cancellationToken = default)
        {
            if (protocolVersion < 2 || protocolVersion > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(protocolVersion), protocolVersion, "The NFS protocol version must be between 2 and 4.");
            }

            if (minorVersion < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minorVersion), minorVersion, "The NFS minor version cannot be negative.");
            }

            if (protocolVersion != 4 && minorVersion != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minorVersion), minorVersion, "Only NFSv4 has minor versions; the minor version must be 0 for NFS protocol version " + protocolVersion + ".");
            }

            if (sessionId.HasValue && sessionId.Value.Length != 16)
            {
                throw new ArgumentException("An NFSv4.1 session ID must be exactly 16 bytes, but " + sessionId.Value.Length + " bytes were supplied.", nameof(sessionId));
            }

            Transport = transport;
            RemoteEndPoint = remoteEndPoint;
            LocalEndPoint = localEndPoint;
            AuthFlavor = authFlavor;
            ProtocolVersion = protocolVersion;
            MinorVersion = minorVersion;
            AuthSys = authSys;
            GssPrincipal = string.IsNullOrEmpty(gssPrincipal) ? null : gssPrincipal;
            GssService = gssService;
            ClientCertificate = clientCertificate;
            _SessionId = sessionId.HasValue ? sessionId.Value.ToArray() : null;
            ClientId = clientId;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the transport the call arrived on.
        /// </summary>
        public NfsTransportKind Transport { get; }

        /// <summary>
        /// Gets the remote (client) endpoint, or <c>null</c> when unknown.
        /// </summary>
        public IPEndPoint? RemoteEndPoint { get; }

        /// <summary>
        /// Gets the local (server) endpoint the call arrived at, or <c>null</c> when unknown.
        /// </summary>
        public IPEndPoint? LocalEndPoint { get; }

        /// <summary>
        /// Gets the ONC RPC authentication flavor of the call credential.
        /// </summary>
        public NfsAuthFlavor AuthFlavor { get; }

        /// <summary>
        /// Gets the <c>AUTH_SYS</c> credentials (RFC 5531 Appendix A), or <c>null</c> when the call did not use <c>AUTH_SYS</c>.
        /// </summary>
        public NfsAuthSysCredential? AuthSys { get; }

        /// <summary>
        /// Gets the authenticated RPCSEC_GSS initiator principal, or <c>null</c> when the call is not an authenticated RPCSEC_GSS data call.
        /// </summary>
        public string? GssPrincipal { get; }

        /// <summary>
        /// Gets the RPCSEC_GSS protection service of the call, or <c>null</c> when the call is not an RPCSEC_GSS data call.
        /// </summary>
        public NfsGssServiceLevel? GssService { get; }

        /// <summary>
        /// Gets the realm of the authenticated RPCSEC_GSS initiator (for Kerberos, the client realm of the ticket, for
        /// example <c>EXAMPLE.TEST</c> for <c>alice@EXAMPLE.TEST</c>), or <c>null</c> when the call is not an authenticated
        /// RPCSEC_GSS data call or the principal names no realm. A host serving several realms or tenants decides from it
        /// (and <see cref="GssServicePrincipal"/>) whose user the caller is.
        /// </summary>
        public string? GssRealm { get; init; }

        /// <summary>
        /// Gets the authenticated RPCSEC_GSS initiator principal without its realm (for example <c>alice</c> or
        /// <c>nfs/client.example.test</c>), or <c>null</c> when <see cref="GssPrincipal"/> is null.
        /// </summary>
        public string? GssPrincipalName { get; init; }

        /// <summary>
        /// Gets the service principal the client authenticated to (for Kerberos with
        /// <c>OpenNfsManagedKerberosMechanism</c>, the ticket's server principal and realm, for example
        /// <c>nfs/server.example.test@EXAMPLE.TEST</c>), or <c>null</c> when the mechanism does not report it. Its realm
        /// names the keys the server used, which differs from <see cref="GssRealm"/> for a client that crossed a realm
        /// trust.
        /// </summary>
        public string? GssServicePrincipal { get; init; }

        /// <summary>
        /// Gets the RPC connection the call arrived on, or null when the context was not built from a call. The server
        /// uses it to record the export a client named (MOUNT, SECINFO) for later RPCSEC_GSS key selection.
        /// </summary>
        internal OpenNFS.Rpc.Transport.RpcConnectionInfo? Connection { get; init; }

        /// <summary>
        /// Gets the client certificate presented over RPC-with-TLS (RFC 9289), or <c>null</c> when TLS is not in use or no certificate was presented.
        /// </summary>
        public X509Certificate2? ClientCertificate { get; }

        /// <summary>
        /// Gets the NFS protocol version of the call (<c>3</c> or <c>4</c>).
        /// </summary>
        public int ProtocolVersion { get; }

        /// <summary>
        /// Gets the NFSv4 minor version of the call, or <c>0</c> for NFSv3.
        /// </summary>
        public int MinorVersion { get; }

        /// <summary>
        /// Gets the 16-byte NFSv4.1 or later session ID of the call, or <c>null</c> when the call has no session.
        /// </summary>
        public ReadOnlyMemory<byte>? SessionId
        {
            get
            {
                if (_SessionId is null)
                {
                    return null;
                }

                return new ReadOnlyMemory<byte>(_SessionId);
            }
        }

        /// <summary>
        /// Gets the NFSv4 client ID the call is bound to, or <c>null</c> when unknown.
        /// </summary>
        public ulong? ClientId { get; }

        /// <summary>
        /// Gets the cancellation token of the protocol call.
        /// </summary>
        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Gets the effective user ID asserted by an <c>AUTH_SYS</c> credential, or <c>null</c> when the call did not use <c>AUTH_SYS</c>.
        /// </summary>
        public uint? Uid
        {
            get
            {
                return AuthSys?.Uid;
            }
        }

        /// <summary>
        /// Gets the effective group ID asserted by an <c>AUTH_SYS</c> credential, or <c>null</c> when the call did not use <c>AUTH_SYS</c>.
        /// </summary>
        public uint? Gid
        {
            get
            {
                return AuthSys?.Gid;
            }
        }

        internal NfsCallerContext WithSession(ReadOnlyMemory<byte>? sessionId, ulong? clientId)
        {
            return new NfsCallerContext(
                Transport,
                RemoteEndPoint,
                LocalEndPoint,
                AuthFlavor,
                ProtocolVersion,
                MinorVersion,
                AuthSys,
                GssPrincipal,
                GssService,
                ClientCertificate,
                sessionId,
                clientId,
                CancellationToken)
            {
                GssRealm = GssRealm,
                GssPrincipalName = GssPrincipalName,
                GssServicePrincipal = GssServicePrincipal,
                Connection = Connection,
            };
        }
    }
}
