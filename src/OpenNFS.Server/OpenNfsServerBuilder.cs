namespace OpenNFS.Server
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.Kerberos;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;
    using OpenNFS.Server.WriteVerifiers;

    /// <summary>
    /// Builder for the initial OpenNFS server configuration surface.
    /// </summary>
    public sealed class OpenNfsServerBuilder
    {
        private readonly List<OpenNfsExportDefinition> _ConfiguredExports = new List<OpenNfsExportDefinition>();
        private INfsAcls? _Acls;
        private INfsAttributeMutation? _AttributeMutation;
        private INfsCopyClone? _CopyClone;
        private INfsDelegations? _Delegations;
        private INfsExportProvider? _ExportProvider;
        private INfsMountAuthorization? _MountAuthorization;
        private IFileHandleProvider? _FileHandleProvider;
        private byte[]? _FileHandleSecret;
        private INfsFileSystem? _FileSystem;
        private INfsIdMapper? _IdMapper;
        private INfsLocking? _Locking;
        private INfsSparse? _Sparse;
        private IRpcSecGssMechanism? _RpcSecGssMechanism;
        private RpcSecGssServerOptions? _RpcSecGssOptions;
        private NfsStateSettings? _StateSettings;
        private NfsDelegationSettings? _DelegationSettings;
        private RpcProxyProtocolOptions? _ProxyProtocol;
        private RpcServerLimits? _TransportLimits;
        private OpenNfsServerIdentity? _ServerIdentity;
        private RpcTlsServerOptions? _Tls;
        private OpenNfsListeners _TlsRequiredListeners;
        private INfsWriteVerifierProvider? _WriteVerifierProvider;
        private bool _EnableUdpForNfsV3;
        private string _ListenerAddress = "0.0.0.0";
        private int _ListenerPort = 2049;
        private int _MaximumConnections = 256;
        private int _MaximumIoSize = OpenNfsServerSettings.DefaultMaximumIoSize;
        private string _ServerName = "OpenNFS";

        /// <summary>
        /// Sets the display name for the configured server.
        /// </summary>
        /// <param name="serverName">Server display name.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="serverName"/> is empty or whitespace.</exception>
        public OpenNfsServerBuilder WithServerName(string serverName)
        {
            if (string.IsNullOrWhiteSpace(serverName))
            {
                throw new ArgumentException("The server name must contain a non-empty value.", nameof(serverName));
            }

            _ServerName = serverName;
            return this;
        }

        /// <summary>
        /// Sets the listener address for future server binding.
        /// </summary>
        /// <param name="listenerAddress">Listener address.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="listenerAddress"/> is empty or whitespace.</exception>
        public OpenNfsServerBuilder WithListenerAddress(string listenerAddress)
        {
            if (string.IsNullOrWhiteSpace(listenerAddress))
            {
                throw new ArgumentException("The listener address must contain a non-empty value.", nameof(listenerAddress));
            }

            _ListenerAddress = listenerAddress;
            return this;
        }

        /// <summary>
        /// Sets the listener port for future NFS traffic.
        /// </summary>
        /// <param name="listenerPort">Listener port between 1 and 65535.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="listenerPort"/> is outside the supported range.</exception>
        public OpenNfsServerBuilder WithListenerPort(int listenerPort)
        {
            if (listenerPort < 1 || listenerPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(listenerPort), listenerPort, "The listener port must be between 1 and 65535.");
            }

            _ListenerPort = listenerPort;
            return this;
        }

        /// <summary>
        /// Enables or disables UDP for future NFSv3-era traffic.
        /// </summary>
        /// <param name="enableUdpForNfsV3">True to enable UDP for future NFSv3-era traffic.</param>
        /// <returns>The current builder instance.</returns>
        public OpenNfsServerBuilder WithUdpForNfsV3(bool enableUdpForNfsV3)
        {
            _EnableUdpForNfsV3 = enableUdpForNfsV3;
            return this;
        }

        /// <summary>
        /// Sets the maximum number of future inbound transport connections.
        /// </summary>
        /// <param name="maximumConnections">Maximum connection count between 1 and 65535.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumConnections"/> is outside the supported range.</exception>
        public OpenNfsServerBuilder WithMaximumConnections(int maximumConnections)
        {
            if (maximumConnections < 1 || maximumConnections > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumConnections), maximumConnections, "The maximum connection count must be between 1 and 65535.");
            }

            _MaximumConnections = maximumConnections;
            return this;
        }

        /// <summary>
        /// Sets the largest READ, WRITE, READDIR and READDIRPLUS transfer of the NFSv3 and NFSv4.0 servers; see
        /// <see cref="OpenNfsServerSettings.MaximumIoSize"/>.
        /// </summary>
        /// <param name="maximumIoSize">
        /// Size in bytes. Default value: <see cref="OpenNfsServerSettings.DefaultMaximumIoSize"/>.
        /// Minimum value: <see cref="OpenNfsServerSettings.MinimumMaximumIoSize"/>.
        /// Maximum value: <see cref="OpenNfsServerSettings.MaximumMaximumIoSize"/>.
        /// </param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumIoSize"/> is outside the supported range.</exception>
        public OpenNfsServerBuilder WithMaximumIoSize(int maximumIoSize)
        {
            if (maximumIoSize < OpenNfsServerSettings.MinimumMaximumIoSize || maximumIoSize > OpenNfsServerSettings.MaximumMaximumIoSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumIoSize),
                    maximumIoSize,
                    "The maximum I/O size must be between " + OpenNfsServerSettings.MinimumMaximumIoSize + " and " + OpenNfsServerSettings.MaximumMaximumIoSize + " bytes.");
            }

            _MaximumIoSize = maximumIoSize;
            return this;
        }

        /// <summary>
        /// Reads PROXY protocol headers (versions 1 and 2) from trusted load balancers on every TCP listener, so that
        /// <see cref="NfsCallerContext.RemoteEndPoint"/>, mount authorization, locks and logs see the client's address, and
        /// <see cref="NfsCallerContext.LocalEndPoint"/> the address the client connected to.
        /// </summary>
        /// <param name="options">The settings. Name the load balancers in <see cref="RpcProxyProtocolOptions.TrustedNetworks"/>.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
        public OpenNfsServerBuilder UseProxyProtocol(RpcProxyProtocolOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _ProxyProtocol = options;
            return this;
        }

        /// <summary>
        /// Sets the per-connection transport limits (maximum RPC record length, whole-record timeout, idle timeout, reply
        /// write timeout) every listener enforces. The builder keeps a copy. See <see cref="RpcServerLimits"/> for defaults.
        /// </summary>
        /// <param name="limits">The limits. Must not be null.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="limits"/> is null.</exception>
        public OpenNfsServerBuilder WithTransportLimits(RpcServerLimits limits)
        {
            ArgumentNullException.ThrowIfNull(limits);
            _TransportLimits = limits.Clone();
            return this;
        }

        /// <summary>
        /// Assigns an export provider for host-defined export discovery.
        /// </summary>
        /// <param name="exportProvider">Export provider to associate with the settings.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="exportProvider"/> is null.</exception>
        public OpenNfsServerBuilder UseExportProvider(INfsExportProvider exportProvider)
        {
            ArgumentNullException.ThrowIfNull(exportProvider);
            _ExportProvider = exportProvider;
            return this;
        }

        /// <summary>
        /// Assigns the optional mount-authorization contract used to filter visible exports and authorize mount requests.
        /// </summary>
        /// <param name="mountAuthorization">Mount-authorization contract to associate with the settings.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="mountAuthorization"/> is null.</exception>
        public OpenNfsServerBuilder UseMountAuthorization(INfsMountAuthorization mountAuthorization)
        {
            ArgumentNullException.ThrowIfNull(mountAuthorization);
            _MountAuthorization = mountAuthorization;
            return this;
        }

        /// <summary>
        /// Assigns the filehandle provider used to create and resolve stable server-side filehandles.
        /// </summary>
        /// <param name="fileHandleProvider">Filehandle provider to associate with the settings.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileHandleProvider"/> is null.</exception>
        public OpenNfsServerBuilder UseFileHandleProvider(IFileHandleProvider fileHandleProvider)
        {
            ArgumentNullException.ThrowIfNull(fileHandleProvider);
            _FileHandleProvider = fileHandleProvider;
            return this;
        }

        /// <summary>
        /// Sets the secret the default <see cref="IntrinsicHandleProvider"/> authenticates filehandles with
        /// (<see cref="OpenNfsServerSettings.FileHandleSecret"/>). Give every node of a cluster the same secret. Cannot be
        /// combined with <see cref="UseFileHandleProvider"/>; a configured provider keeps its own secret.
        /// </summary>
        /// <param name="secret">
        /// The secret; the builder keeps a copy.
        /// Minimum length: <see cref="IntrinsicHandleProvider.MinimumSecretLengthBytes"/> bytes.
        /// Maximum length: <see cref="IntrinsicHandleProvider.MaximumSecretLengthBytes"/> bytes.
        /// </param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="secret"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="secret"/> has an unsupported length.</exception>
        public OpenNfsServerBuilder UseFileHandleSecret(byte[] secret)
        {
            ArgumentNullException.ThrowIfNull(secret);
            IntrinsicHandleProvider.ValidateSecret(secret, nameof(secret));
            _FileHandleSecret = (byte[])secret.Clone();
            return this;
        }

        /// <summary>
        /// Loads the filehandle secret from <paramref name="path"/>, creating a random one there first when the file does
        /// not exist (<see cref="IntrinsicHandleProvider.LoadOrCreateSecretFile"/>), and uses it as
        /// <see cref="UseFileHandleSecret"/> does. Keep the file with the server's other persistent state (for example
        /// beside the <c>INfsStateStore</c> data or the <c>DurableFileHandleProvider</c> state directory) so that
        /// handles stay valid across restarts.
        /// </summary>
        /// <param name="path">Path of the secret file.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null, empty, or whitespace.</exception>
        /// <exception cref="System.IO.InvalidDataException">Thrown when the file does not hold a secret of a supported length.</exception>
        /// <exception cref="System.IO.IOException">Thrown when the file cannot be read or written.</exception>
        public OpenNfsServerBuilder UseFileHandleSecretFile(string path)
        {
            _FileHandleSecret = IntrinsicHandleProvider.LoadOrCreateSecretFile(path);
            return this;
        }

        /// <summary>
        /// Assigns the mandatory server-side file system contract.
        /// </summary>
        /// <param name="fileSystem">File system contract used to validate and later resolve exported paths.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileSystem"/> is null.</exception>
        public OpenNfsServerBuilder UseFileSystem(INfsFileSystem fileSystem)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            _FileSystem = fileSystem;
            return this;
        }

        /// <summary>
        /// Assigns the built-in disk-backed server-side file system contract.
        /// </summary>
        /// <returns>The current builder instance.</returns>
        public OpenNfsServerBuilder UseLocalFileSystem()
        {
            _FileSystem = LocalNfsFileSystem.Default;
            return this;
        }

        /// <summary>
        /// Assigns the optional locking capability contract.
        /// </summary>
        /// <param name="locking">Locking capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="locking"/> is null.</exception>
        public OpenNfsServerBuilder UseLocking(INfsLocking locking)
        {
            ArgumentNullException.ThrowIfNull(locking);
            _Locking = locking;
            return this;
        }

        /// <summary>
        /// Lets the state store alone decide on byte-range locks, for a host without a lock manager of its own. NLM, which is
        /// served only with a locking capability, and NFSv4 then share one set of locks, across every instance that shares
        /// the store (see <see cref="UseStateSettings"/>); <see cref="NfsStateSettings.LockConflictScope"/> is not used.
        /// Use <see cref="UseLocking"/> instead when locks must also hold against other users of the storage.
        /// </summary>
        /// <returns>The current builder instance.</returns>
        public OpenNfsServerBuilder UseStateStoreLocking()
        {
            _Locking = GrantAllNfsLocking.Instance;
            return this;
        }

        /// <summary>
        /// Assigns the state-sharing and grace settings (state store, instance id, grace period). Build each server
        /// instance with its own <see cref="NfsStateSettings"/> object. See <c>docs/clustering.md</c>.
        /// </summary>
        /// <param name="stateSettings">State settings for the server instance.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="stateSettings"/> is null.</exception>
        public OpenNfsServerBuilder UseStateSettings(NfsStateSettings stateSettings)
        {
            ArgumentNullException.ThrowIfNull(stateSettings);
            _StateSettings = stateSettings;
            return this;
        }

        /// <summary>
        /// Assigns the open delegation settings of the NFSv4 servers (RFC 7530 Section 10 and RFC 8881 Section 10). Set
        /// <see cref="NfsDelegationSettings.Enabled"/> to grant delegations. See <c>docs/delegations.md</c>.
        /// </summary>
        /// <param name="delegationSettings">Delegation settings for the server instance.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="delegationSettings"/> is null.</exception>
        public OpenNfsServerBuilder UseDelegationSettings(NfsDelegationSettings delegationSettings)
        {
            ArgumentNullException.ThrowIfNull(delegationSettings);
            _DelegationSettings = delegationSettings;
            return this;
        }

        /// <summary>
        /// Assigns the optional ACL capability contract.
        /// </summary>
        /// <param name="acls">ACL capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="acls"/> is null.</exception>
        public OpenNfsServerBuilder UseAcls(INfsAcls acls)
        {
            ArgumentNullException.ThrowIfNull(acls);
            _Acls = acls;
            return this;
        }

        /// <summary>
        /// Assigns the optional delegations capability contract.
        /// </summary>
        /// <param name="delegations">Delegations capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="delegations"/> is null.</exception>
        public OpenNfsServerBuilder UseDelegations(INfsDelegations delegations)
        {
            ArgumentNullException.ThrowIfNull(delegations);
            _Delegations = delegations;
            return this;
        }

        /// <summary>
        /// Assigns the optional copy and clone capability contract.
        /// </summary>
        /// <param name="copyClone">Copy and clone capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="copyClone"/> is null.</exception>
        public OpenNfsServerBuilder UseCopyClone(INfsCopyClone copyClone)
        {
            ArgumentNullException.ThrowIfNull(copyClone);
            _CopyClone = copyClone;
            return this;
        }

        /// <summary>
        /// Assigns the optional sparse-file capability contract.
        /// </summary>
        /// <param name="sparse">Sparse-file capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="sparse"/> is null.</exception>
        public OpenNfsServerBuilder UseSparseFiles(INfsSparse sparse)
        {
            ArgumentNullException.ThrowIfNull(sparse);
            _Sparse = sparse;
            return this;
        }

        /// <summary>
        /// Assigns the optional attribute-mutation capability contract used by NFSv3 <c>SETATTR</c> and NFSv4.0 <c>SETATTR</c>
        /// for size (truncate or extend), timestamp, and mode changes.
        /// A file system that implements <see cref="INfsAttributeMutation"/> is discovered automatically; this method overrides it.
        /// </summary>
        /// <param name="attributeMutation">Attribute-mutation capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="attributeMutation"/> is null.</exception>
        public OpenNfsServerBuilder UseAttributeMutation(INfsAttributeMutation attributeMutation)
        {
            ArgumentNullException.ThrowIfNull(attributeMutation);
            _AttributeMutation = attributeMutation;
            return this;
        }

        /// <summary>
        /// Assigns the optional identity-mapping capability contract.
        /// </summary>
        /// <param name="idMapper">Identity-mapping capability contract.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="idMapper"/> is null.</exception>
        public OpenNfsServerBuilder UseIdMapper(INfsIdMapper idMapper)
        {
            ArgumentNullException.ThrowIfNull(idMapper);
            _IdMapper = idMapper;
            return this;
        }

        /// <summary>
        /// Registers an RPCSEC_GSS mechanism with the server. When set, inbound calls that arrive
        /// with <c>auth_flavor.RPCSEC_GSS</c> credentials are routed through this mechanism for
        /// context establishment, MIC verification, and (for the privacy service) Wrap / Unwrap.
        /// </summary>
        /// <param name="mechanism">The mechanism to register. Typically an
        /// <c>OpenNfsKerberosMechanism</c> backed by a configured Kerberos KDC.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="mechanism"/> is null.</exception>
        public OpenNfsServerBuilder UseRpcSecGssMechanism(IRpcSecGssMechanism mechanism)
        {
            ArgumentNullException.ThrowIfNull(mechanism);
            _RpcSecGssMechanism = mechanism;
            return this;
        }

        /// <summary>
        /// Registers an RPCSEC_GSS mechanism with the server, as <see cref="UseRpcSecGssMechanism(IRpcSecGssMechanism)"/>, and
        /// sets the RPCSEC_GSS limits (sequence window, number of contexts kept).
        /// </summary>
        /// <param name="mechanism">The mechanism to register.</param>
        /// <param name="options">The limits. The builder keeps a copy.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="mechanism"/> or <paramref name="options"/> is null.</exception>
        public OpenNfsServerBuilder UseRpcSecGssMechanism(IRpcSecGssMechanism mechanism, RpcSecGssServerOptions options)
        {
            ArgumentNullException.ThrowIfNull(mechanism);
            ArgumentNullException.ThrowIfNull(options);
            _RpcSecGssMechanism = mechanism;
            _RpcSecGssOptions = new RpcSecGssServerOptions { SequenceWindowSize = options.SequenceWindowSize, MaximumContexts = options.MaximumContexts };
            return this;
        }

        /// <summary>
        /// Registers the managed Kerberos V5 RPCSEC_GSS mechanism (<see cref="OpenNfsManagedKerberosMechanism"/>), whose
        /// service keys come from <see cref="OpenNfsManagedKerberosMechanismOptions.Acceptor"/>, so one server accepts
        /// principals of several realms with a key set per realm, connection or export. Equivalent to
        /// <c>UseRpcSecGssMechanism(new OpenNfsManagedKerberosMechanism(options))</c>. The system-GSSAPI
        /// <c>OpenNfsKerberosMechanism</c> stays available through <see cref="UseRpcSecGssMechanism(IRpcSecGssMechanism)"/>.
        /// </summary>
        /// <param name="options">The mechanism options; read once.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
        public OpenNfsServerBuilder UseManagedKerberos(OpenNfsManagedKerberosMechanismOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _RpcSecGssMechanism = new OpenNfsManagedKerberosMechanism(options);
            return this;
        }

        /// <summary>
        /// Enables RPC-with-TLS (RFC 9289) on every TCP listener and optionally requires it on some of them.
        /// </summary>
        /// <remarks>
        /// Every listener answers the AUTH_TLS probe with STARTTLS and upgrades the same connection to TLS 1.3. Listeners named in
        /// <paramref name="requireTlsOn"/> additionally reject every call made before the upgrade with <c>AUTH_ERROR</c> and
        /// <c>AUTH_TOOWEAK</c>. RFC 9289 Section 4.1 requires a server to use the same ports with and without TLS, so no separate
        /// port is opened. See <c>docs/rpc-with-tls.md</c>.
        /// </remarks>
        /// <param name="tls">The server TLS options.</param>
        /// <param name="requireTlsOn">
        /// The listeners that refuse cleartext calls. Default value: <see cref="OpenNfsListeners.None"/> (TLS is offered, not required).
        /// </param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="tls"/> is null.</exception>
        public OpenNfsServerBuilder UseTls(RpcTlsServerOptions tls, OpenNfsListeners requireTlsOn = OpenNfsListeners.None)
        {
            ArgumentNullException.ThrowIfNull(tls);
            _Tls = tls;
            _TlsRequiredListeners = requireTlsOn;
            return this;
        }

        /// <summary>
        /// Sets the NFSv4.1 server owner (major and minor ID) and server scope returned by EXCHANGE_ID
        /// (RFC 8881 Section 2.10.4 and Section 2.10.5).
        /// </summary>
        /// <remarks>
        /// When this is not called, the identity is <see cref="OpenNfsServerIdentity.FromServerName"/> applied to the
        /// server name. Cluster nodes that share filehandles and state may share a scope; nodes must not share an owner
        /// major and minor pair unless they really are one server for trunking purposes. See <see cref="OpenNfsServerIdentity"/>.
        /// </remarks>
        /// <param name="serverIdentity">The identity to advertise.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="serverIdentity"/> is null.</exception>
        public OpenNfsServerBuilder WithServerIdentity(OpenNfsServerIdentity serverIdentity)
        {
            ArgumentNullException.ThrowIfNull(serverIdentity);
            _ServerIdentity = serverIdentity;
            return this;
        }

        /// <summary>
        /// Sets the provider of the write verifier returned by WRITE and COMMIT for NFSv3, NFSv4.0, and NFSv4.1 and later
        /// (RFC 1813 Section 3.3.7; RFC 8881 Section 18.32.3).
        /// </summary>
        /// <remarks>
        /// When this is not called, each built settings instance gets a new <see cref="RandomNfsWriteVerifierProvider"/>.
        /// The verifier must change whenever data the server acknowledged as UNSTABLE may have been lost.
        /// </remarks>
        /// <param name="writeVerifierProvider">The provider.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="writeVerifierProvider"/> is null.</exception>
        public OpenNfsServerBuilder UseWriteVerifierProvider(INfsWriteVerifierProvider writeVerifierProvider)
        {
            ArgumentNullException.ThrowIfNull(writeVerifierProvider);
            _WriteVerifierProvider = writeVerifierProvider;
            return this;
        }

        /// <summary>
        /// Sets a fixed write verifier returned by WRITE and COMMIT for NFSv3, NFSv4.0, and NFSv4.1 and later.
        /// </summary>
        /// <param name="writeVerifier">The verifier. Must contain exactly 8 bytes. The value is copied.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="writeVerifier"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="writeVerifier"/> does not contain exactly 8 bytes.</exception>
        public OpenNfsServerBuilder WithWriteVerifier(byte[] writeVerifier)
        {
            return UseWriteVerifierProvider(new FixedNfsWriteVerifierProvider(writeVerifier));
        }

        /// <summary>
        /// Adds a static export definition to the configured server surface.
        /// </summary>
        /// <param name="exportDefinition">Export definition to add.</param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="exportDefinition"/> is null.</exception>
        public OpenNfsServerBuilder AddExport(OpenNfsExportDefinition exportDefinition)
        {
            ArgumentNullException.ThrowIfNull(exportDefinition);
            _ConfiguredExports.Add(exportDefinition);
            return this;
        }

        /// <summary>
        /// Adds a static export definition to the configured server surface.
        /// </summary>
        /// <param name="exportPath">
        /// Client-visible export path.
        /// The value must begin with <c>/</c>.
        /// </param>
        /// <param name="sourcePath">Host-local source path that backs the export.</param>
        /// <param name="readOnly">
        /// True to advertise the export as read-only.
        /// Default value: <c>false</c>.
        /// </param>
        /// <returns>The current builder instance.</returns>
        /// <exception cref="ArgumentException">Thrown when a path value is empty, whitespace, or structurally invalid.</exception>
        public OpenNfsServerBuilder AddExport(string exportPath, string sourcePath, bool readOnly = false)
        {
            return AddExport(new OpenNfsExportDefinition(exportPath, sourcePath, readOnly));
        }

        /// <summary>
        /// Resolves and validates the exports exposed by the current builder state.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The validated export definitions.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the mandatory file system contract has not been configured.</exception>
        public Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken = default)
        {
            return Build().GetExportsAsync(cancellationToken);
        }

        /// <summary>
        /// Resolves and validates the exports exposed by the current builder state using an explicit request context.
        /// </summary>
        /// <param name="request">Request context for the export-resolution operation.</param>
        /// <returns>The response context containing the validated export definitions.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the mandatory file system contract has not been configured.</exception>
        public Task<NfsGetExportsResponse> GetExportsAsync(NfsGetExportsRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Build().GetExportsAsync(request);
        }

        /// <summary>
        /// Builds an immutable settings object from the current builder state.
        /// </summary>
        /// <returns>The configured server settings.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the mandatory file system contract has not been configured, or when a filehandle secret is combined
        /// with a configured filehandle provider.
        /// </exception>
        public OpenNfsServerSettings BuildSettings()
        {
            if (_FileSystem is null)
            {
                throw new InvalidOperationException("A server file system must be configured via UseFileSystem before building server settings or a server.");
            }

            return new OpenNfsServerSettings(
                fileSystem: _FileSystem,
                serverName: _ServerName,
                listenerAddress: _ListenerAddress,
                listenerPort: _ListenerPort,
                enableUdpForNfsV3: _EnableUdpForNfsV3,
                maximumConnections: _MaximumConnections,
                exportProvider: ResolveExportProvider(),
                mountAuthorization: _MountAuthorization ?? AllowAllNfsMountAuthorization.Instance,
                fileHandleProvider: _FileHandleProvider,
                locking: ResolveLocking(),
                acls: ResolveAcls(),
                delegations: ResolveDelegations(),
                copyClone: ResolveCopyClone(),
                sparse: ResolveSparse(),
                idMapper: ResolveIdMapper(),
                rpcSecGssMechanism: _RpcSecGssMechanism,
                attributeMutation: ResolveAttributeMutation())
            {
                State = _StateSettings ?? new NfsStateSettings(),
                Delegations = _DelegationSettings ?? new NfsDelegationSettings(),
                MaximumIoSize = _MaximumIoSize,
                ProxyProtocol = _ProxyProtocol,
                TransportLimits = _TransportLimits ?? new RpcServerLimits(),
                RpcSecGssOptions = _RpcSecGssOptions ?? new RpcSecGssServerOptions(),
            }
                .ApplyIdentityOptions(_ServerIdentity, _WriteVerifierProvider)
                .ApplyTlsOptions(_Tls, _TlsRequiredListeners)
                .ApplyFileHandleSecret(_FileHandleSecret);
        }

        /// <summary>
        /// Builds a server wrapper around the current immutable settings.
        /// </summary>
        /// <returns>The configured server wrapper.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the mandatory file system contract has not been configured.</exception>
        public OpenNfsServer Build()
        {
            return new OpenNfsServer(BuildSettings());
        }

        /// <summary>
        /// Builds the primary runnable server-application surface over the current builder state.
        /// </summary>
        /// <returns>The configured server application.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the mandatory file system contract has not been configured.</exception>
        public OpenNfsServerApplication BuildApplication()
        {
            OpenNfsServerSettings settings = BuildSettings();
            return BuildApplication(
                new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = settings.ListenerAddress,
                    NfsPort = settings.ListenerPort,
                });
        }

        /// <summary>
        /// Builds the primary runnable server-application surface over the current builder state.
        /// </summary>
        /// <param name="applicationOptions">Application listener options.</param>
        /// <returns>The configured server application.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="applicationOptions"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the mandatory file system contract has not been configured.</exception>
        public OpenNfsServerApplication BuildApplication(OpenNfsServerApplicationOptions applicationOptions)
        {
            ArgumentNullException.ThrowIfNull(applicationOptions);
            return new OpenNfsServerApplication(Build(), applicationOptions);
        }

        private INfsExportProvider ResolveExportProvider()
        {
            if (_ConfiguredExports.Count < 1)
            {
                return _ExportProvider ?? EmptyNfsExportProvider.Instance;
            }

            INfsExportProvider staticProvider = new StaticNfsExportProvider(_ConfiguredExports);

            if (_ExportProvider is null)
            {
                return staticProvider;
            }

            return new CompositeNfsExportProvider(new INfsExportProvider[]
            {
                staticProvider,
                _ExportProvider,
            });
        }

        private INfsLocking? ResolveLocking()
        {
            return _Locking ?? _FileSystem as INfsLocking;
        }

        private INfsAcls? ResolveAcls()
        {
            return _Acls ?? _FileSystem as INfsAcls;
        }

        private INfsDelegations? ResolveDelegations()
        {
            return _Delegations ?? _FileSystem as INfsDelegations;
        }

        private INfsCopyClone? ResolveCopyClone()
        {
            return _CopyClone ?? _FileSystem as INfsCopyClone;
        }

        private INfsSparse? ResolveSparse()
        {
            return _Sparse ?? _FileSystem as INfsSparse;
        }

        private INfsIdMapper? ResolveIdMapper()
        {
            return _IdMapper ?? _FileSystem as INfsIdMapper;
        }

        private INfsAttributeMutation? ResolveAttributeMutation()
        {
            return _AttributeMutation ?? _FileSystem as INfsAttributeMutation;
        }
    }
}
