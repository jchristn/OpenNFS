namespace OpenNFS.Server
{
    using System;
    using OpenNFS.Rpc.Security.Kerberos;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Internal.Telemetry;
    using OpenNFS.Server.State;
    using OpenNFS.Server.WriteVerifiers;

    /// <summary>
    /// Immutable settings for configuring an OpenNFS server host surface.
    /// </summary>
    public sealed class OpenNfsServerSettings
    {
        /// <summary>
        /// Default for <see cref="MaximumIoSize"/>: 1048576 bytes (1 MiB).
        /// </summary>
        public const int DefaultMaximumIoSize = 1024 * 1024;

        /// <summary>
        /// Smallest accepted <see cref="MaximumIoSize"/>: 4096 bytes.
        /// </summary>
        public const int MinimumMaximumIoSize = 4096;

        /// <summary>
        /// Largest accepted <see cref="MaximumIoSize"/>: 16777216 bytes (16 MiB).
        /// </summary>
        public const int MaximumMaximumIoSize = 16 * 1024 * 1024;

        private NfsStateSettings _State = new NfsStateSettings();
        private NfsDelegationSettings _Delegations = new NfsDelegationSettings();
        private int _MaximumIoSize = DefaultMaximumIoSize;
        private RpcServerLimits _TransportLimits = new RpcServerLimits();
        private RpcSecGssAuthenticator _RpcSecGssAuthenticator = null!;
        private RpcSecGssServerFilter _RpcSecGssFilter = null!;
        private uint _RpcSecGssWindow;
        private int _RpcSecGssMaximumContexts;
        private RpcConnectionGate? _ConnectionGate;
        private OpenNfsServerIdentity? _ServerIdentity;
        private readonly FileHandles.FileHandleSecretHolder? _DefaultFileHandleSecret;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsServerSettings"/> class.
        /// </summary>
        /// <param name="fileSystem">Mandatory file system contract used to validate and later resolve exported source paths.</param>
        /// <param name="serverName">
        /// Display name for the configured server.
        /// Default value: <c>OpenNFS</c>.
        /// </param>
        /// <param name="listenerAddress">
        /// Listener address for future server binding.
        /// Default value: <c>0.0.0.0</c>.
        /// </param>
        /// <param name="listenerPort">
        /// Listener port for future NFS traffic.
        /// Default value: <c>2049</c>.
        /// Minimum value: <c>1</c>.
        /// Maximum value: <c>65535</c>.
        /// </param>
        /// <param name="enableUdpForNfsV3">
        /// True to allow future UDP handling for NFSv3-era traffic.
        /// Default value: <c>false</c>.
        /// </param>
        /// <param name="maximumConnections">
        /// Maximum number of future inbound transport connections.
        /// Default value: <c>256</c>.
        /// Minimum value: <c>1</c>.
        /// Maximum value: <c>65535</c>.
        /// </param>
        /// <param name="exportProvider">
        /// Export provider for host-defined export discovery.
        /// Default value: an empty provider when no exports have been configured.
        /// </param>
        /// <param name="mountAuthorization">
        /// Optional mount-authorization contract used to filter visible exports and authorize mount requests.
        /// Default value: <see cref="Internal.AllowAllNfsMountAuthorization.Instance"/>.
        /// </param>
        /// <param name="fileHandleProvider">
        /// Filehandle provider used to create and resolve stable server-side filehandles.
        /// Default value: a new <see cref="FileHandles.IntrinsicHandleProvider"/> for these settings, keyed with
        /// <see cref="FileHandleSecret"/>.
        /// </param>
        /// <param name="locking">Optional locking capability contract.</param>
        /// <param name="acls">Optional ACL capability contract.</param>
        /// <param name="delegations">Optional delegations capability contract.</param>
        /// <param name="copyClone">Optional copy and clone capability contract.</param>
        /// <param name="sparse">Optional sparse-file capability contract.</param>
        /// <param name="idMapper">Optional identity-mapping capability contract.</param>
        /// <remarks>
        /// When <paramref name="fileSystem"/> also implements <see cref="INfsAttributeMutation"/>, it is registered as the
        /// attribute-mutation (SETATTR) capability automatically.
        /// </remarks>
        /// <param name="rpcSecGssMechanism">Optional RPCSEC_GSS mechanism. When set, inbound calls
        /// arriving with <c>auth_flavor.RPCSEC_GSS</c> credentials are routed through this mechanism
        /// for context establishment, MIC verification, and (for the privacy service) Wrap / Unwrap.
        /// When null, the server still accepts <c>AUTH_NONE</c> and <c>AUTH_SYS</c> traffic but
        /// rejects RPCSEC_GSS calls with <c>AUTH_TOOWEAK</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileSystem"/> or <paramref name="fileHandleProvider"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a text input is empty or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a numeric value is outside the supported range.</exception>
        public OpenNfsServerSettings(
            INfsFileSystem fileSystem,
            string serverName = "OpenNFS",
            string listenerAddress = "0.0.0.0",
            int listenerPort = 2049,
            bool enableUdpForNfsV3 = false,
            int maximumConnections = 256,
            INfsExportProvider? exportProvider = null,
            INfsMountAuthorization? mountAuthorization = null,
            IFileHandleProvider? fileHandleProvider = null,
            INfsLocking? locking = null,
            INfsAcls? acls = null,
            INfsDelegations? delegations = null,
            INfsCopyClone? copyClone = null,
            INfsSparse? sparse = null,
            INfsIdMapper? idMapper = null,
            IRpcSecGssMechanism? rpcSecGssMechanism = null)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);

            if (string.IsNullOrWhiteSpace(serverName))
            {
                throw new ArgumentException("The server name must contain a non-empty value.", nameof(serverName));
            }

            if (string.IsNullOrWhiteSpace(listenerAddress))
            {
                throw new ArgumentException("The listener address must contain a non-empty value.", nameof(listenerAddress));
            }

            if (listenerPort < 1 || listenerPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(listenerPort), listenerPort, "The listener port must be between 1 and 65535.");
            }

            if (maximumConnections < 1 || maximumConnections > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumConnections), maximumConnections, "The maximum connection count must be between 1 and 65535.");
            }

            FileSystem = fileSystem;
            if (fileHandleProvider is null)
            {
                _DefaultFileHandleSecret = new FileHandles.FileHandleSecretHolder(FileHandles.IntrinsicHandleProvider.CreateSecret());
                FileHandleProvider = new FileHandles.IntrinsicHandleProvider(_DefaultFileHandleSecret);
            }
            else
            {
                FileHandleProvider = fileHandleProvider;
            }

            IFileHandleLifecycle? handleLifecycle = FileHandleProvider as IFileHandleLifecycle;
            FileHandlesArePersistent = handleLifecycle?.HandlesArePersistent ?? true;
            // Source identifiers of an INfsObjectIdentity host are opaque and name the object, not a path, so they stay the
            // same across renames; the library cannot combine them into paths for the rename and removal notifications.
            bool opaqueIdentity = fileSystem is INfsObjectIdentity;
            RemovedFiles = opaqueIdentity
                ? null
                : new NfsRemovedFileCoordinator(fileSystem as INfsRemovedFileRetention, handleLifecycle, () => _State);
            InstrumentedFileSystem = new TelemetryNfsFileSystem(fileSystem, opaqueIdentity ? null : handleLifecycle, RemovedFiles);
            ObjectIdentity = fileSystem as INfsObjectIdentity;
            TrackedObjectIdentity = ObjectIdentity is null ? null : new TelemetryNfsObjectIdentity(ObjectIdentity);
            DirectoryPaging = fileSystem as INfsDirectoryPaging;
            InstrumentedDirectoryPaging = DirectoryPaging is null ? null : new TelemetryNfsDirectoryPaging(DirectoryPaging);
            SpecialFiles = fileSystem as INfsSpecialFiles;
            AccessControl = fileSystem as INfsAccessControl;
            SpaceInformation = fileSystem as INfsSpaceInformation;
            ServerName = serverName;
            ListenerAddress = listenerAddress;
            ListenerPort = listenerPort;
            EnableUdpForNfsV3 = enableUdpForNfsV3;
            MaximumConnections = maximumConnections;
            ExportProvider = exportProvider ?? EmptyNfsExportProvider.Instance;
            MountAuthorization = mountAuthorization ?? AllowAllNfsMountAuthorization.Instance;
            InstrumentedMountAuthorization = new TelemetryNfsMountAuthorization(MountAuthorization);
            Capabilities = new NfsServerCapabilities(
                locking,
                acls,
                delegations,
                copyClone,
                sparse,
                idMapper,
                fileSystem as INfsAttributeMutation);
            Capabilities.StateSettings = _State;
            Capabilities.UsesOpaqueIdentity = ObjectIdentity is not null;
            Capabilities.RemovedFiles = RemovedFiles;
            RpcSecGssMechanism = rpcSecGssMechanism;
            _RpcSecGssWindow = RpcSecGssServerOptions.DefaultSequenceWindowSize;
            _RpcSecGssMaximumContexts = RpcSecGssServerOptions.DefaultMaximumContexts;
            BuildRpcSecGss();
        }

        internal OpenNfsServerSettings(
            INfsFileSystem fileSystem,
            string serverName,
            string listenerAddress,
            int listenerPort,
            bool enableUdpForNfsV3,
            int maximumConnections,
            INfsExportProvider? exportProvider,
            INfsMountAuthorization? mountAuthorization,
            IFileHandleProvider? fileHandleProvider,
            INfsLocking? locking,
            INfsAcls? acls,
            INfsDelegations? delegations,
            INfsCopyClone? copyClone,
            INfsSparse? sparse,
            INfsIdMapper? idMapper,
            IRpcSecGssMechanism? rpcSecGssMechanism,
            INfsAttributeMutation? attributeMutation)
            : this(
                fileSystem,
                serverName,
                listenerAddress,
                listenerPort,
                enableUdpForNfsV3,
                maximumConnections,
                exportProvider,
                mountAuthorization,
                fileHandleProvider,
                locking,
                acls,
                delegations,
                copyClone,
                sparse,
                idMapper,
                rpcSecGssMechanism)
        {
            Capabilities = new NfsServerCapabilities(
                locking,
                acls,
                delegations,
                copyClone,
                sparse,
                idMapper,
                attributeMutation);
            Capabilities.StateSettings = _State;
            Capabilities.UsesOpaqueIdentity = ObjectIdentity is not null;
            Capabilities.RemovedFiles = RemovedFiles;
        }

        /// <summary>
        /// Gets the state-sharing and grace settings of this server instance: the <see cref="INfsStateStore"/> its lock
        /// and open state is recorded in, its instance id, and the grace period duration. See <c>docs/clustering.md</c>.
        /// Default value: a new <see cref="NfsStateSettings"/> (a private in-memory store and a 5 minute grace period).
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public NfsStateSettings State
        {
            get => _State;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _State = value;
                Capabilities.StateSettings = value;
            }
        }

        /// <summary>
        /// Gets the open delegation settings (RFC 7530 Section 10 and RFC 8881 Section 10): whether the NFSv4 servers grant
        /// read and write delegations, the callback and recall timeouts, and the limits. See <c>docs/delegations.md</c>.
        /// Default value: a new <see cref="NfsDelegationSettings"/>, which grants no delegations. A host that registers an
        /// <see cref="NfsServerCapabilities.Delegations"/> capability enables delegations as well, with these settings.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public NfsDelegationSettings Delegations
        {
            get => _Delegations;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _Delegations = value;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the NFSv4 servers may grant delegations: <see cref="NfsDelegationSettings.Enabled"/>
        /// is set or the host registered an <see cref="INfsDelegations"/> capability.
        /// </summary>
        internal bool DelegationsEnabled => _Delegations.Enabled || Capabilities.Delegations is not null;

        /// <summary>
        /// Gets the largest READ, WRITE, READDIR and READDIRPLUS transfer the NFSv3 and NFSv4.0 servers accept, in bytes.
        /// It is advertised as rtmax and wtmax in NFSv3 FSINFO (RFC 1813 Section 3.3.19) and as the maxread and maxwrite
        /// attributes in NFSv4.0 (RFC 7530 Section 5.8.2). A READ asking for more is answered with at most this many bytes
        /// (a short read, RFC 1813 Section 3.3.6 and RFC 7530 Section 16.23.4), and the host file system is never asked for
        /// more; a WRITE carrying more writes only this many bytes and reports that count (RFC 1813 Section 3.3.7 and
        /// RFC 7530 Section 16.36.4); the count or maxcount of READDIR and READDIRPLUS is reduced to this value (RFC 1813
        /// Section 3.3.16 and Section 3.3.17, RFC 7530 Section 16.24.4). NFSv4.1 and later use
        /// <c>OpenNfsServerApplicationOptions.Nfs41MaximumIoSize</c> and the session channel limits instead. A WRITE of this size
        /// must also fit the transport record limit: keep <see cref="RpcServerLimits.MaximumRecordLength"/> of
        /// <see cref="TransportLimits"/> at least this value plus <see cref="RpcServerLimits.RecordOverheadAllowance"/> when
        /// raising it above the default.
        /// Default value: <see cref="DefaultMaximumIoSize"/>. Minimum value: <see cref="MinimumMaximumIoSize"/>.
        /// Maximum value: <see cref="MaximumMaximumIoSize"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumIoSize
        {
            get => _MaximumIoSize;
            init
            {
                if (value < MinimumMaximumIoSize || value > MaximumMaximumIoSize)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(MaximumIoSize),
                        value,
                        "The maximum I/O size must be between " + MinimumMaximumIoSize + " and " + MaximumMaximumIoSize + " bytes.");
                }

                _MaximumIoSize = value;
            }
        }

        /// <summary>
        /// Gets the configured file system contract.
        /// </summary>
        public INfsFileSystem FileSystem { get; }

        internal INfsFileSystem InstrumentedFileSystem { get; }

        /// <summary>
        /// Gets the coordinator that keeps files clients hold open reachable after a removal or a replacing rename, and
        /// moves open and lock state along with renamed objects; null for a file system that implements
        /// <see cref="INfsObjectIdentity"/>, whose state keys never contain a path.
        /// </summary>
        internal NfsRemovedFileCoordinator? RemovedFiles { get; }

        /// <summary>
        /// Gets a value indicating whether the filehandle provider's handles are persistent: true unless the provider
        /// implements <see cref="IFileHandleLifecycle"/> and says otherwise. NFSv4 reports it in <c>fh_expire_type</c>.
        /// </summary>
        internal bool FileHandlesArePersistent { get; }

        /// <summary>
        /// Gets the opaque-identity contract of the configured file system, or <c>null</c> when the file system does not
        /// implement <see cref="INfsObjectIdentity"/> and its source identifiers are treated as paths.
        /// </summary>
        public INfsObjectIdentity? ObjectIdentity { get; }

        /// <summary>
        /// Gets the paged directory-read contract of the configured file system, or <c>null</c> when the file system does not
        /// implement <see cref="INfsDirectoryPaging"/> and directories are read whole.
        /// </summary>
        public INfsDirectoryPaging? DirectoryPaging { get; }

        /// <summary>
        /// Gets the special-file create contract of the configured file system, or <c>null</c> when the file system does not
        /// implement <see cref="INfsSpecialFiles"/> and the server refuses to create named pipes, sockets and devices.
        /// </summary>
        public INfsSpecialFiles? SpecialFiles { get; }

        /// <summary>
        /// Gets the access-check contract of the configured file system, or <c>null</c> when the file system does not implement
        /// <see cref="INfsAccessControl"/>, ACCESS grants every right that fits the object, and OPEN is not checked.
        /// </summary>
        public INfsAccessControl? AccessControl { get; }

        /// <summary>
        /// Gets the contract that reports the size and the free space of the configured file system, or <c>null</c> when the file
        /// system does not implement <see cref="INfsSpaceInformation"/>.
        /// </summary>
        public INfsSpaceInformation? SpaceInformation { get; }

        internal INfsObjectIdentity? InstrumentedObjectIdentity => TrackedObjectIdentity;

        internal TelemetryNfsObjectIdentity? TrackedObjectIdentity { get; }

        internal INfsDirectoryPaging? InstrumentedDirectoryPaging { get; }

        internal bool UsesOpaqueIdentity
        {
            get
            {
                return ObjectIdentity is not null;
            }
        }

        internal INfsMountAuthorization InstrumentedMountAuthorization { get; }

        /// <summary>
        /// Gets the configured display name for the server.
        /// </summary>
        public string ServerName { get; }

        /// <summary>
        /// Gets the configured listener address.
        /// </summary>
        public string ListenerAddress { get; }

        /// <summary>
        /// Gets the configured listener port.
        /// </summary>
        public int ListenerPort { get; }

        /// <summary>
        /// Gets a value indicating whether UDP may be used for future NFSv3-era traffic.
        /// </summary>
        public bool EnableUdpForNfsV3 { get; }

        /// <summary>
        /// Gets the largest number of TCP connections the server holds open at once, counted across all of its listeners
        /// (MOUNT, NFSv3, NLM, NSM, NFSv4.0, NFSv4.1, NFSv4.2, and the single NFS port). A connection accepted while the
        /// server is at this limit is closed at once, before anything is read from it, and reported with the
        /// <c>connection_limit</c> close reason.
        /// Default: 256. Minimum: 1. Maximum: 65535.
        /// </summary>
        public int MaximumConnections { get; }

        /// <summary>
        /// Gets the per-connection transport limits every listener enforces: the maximum RPC record length, the whole-record
        /// timeout, the idle timeout, and the reply write timeout. See <see cref="RpcServerLimits"/> for the defaults.
        /// The settings keep their own copy; later changes to the instance passed in have no effect.
        /// Default: a new <see cref="RpcServerLimits"/>. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public RpcServerLimits TransportLimits
        {
            get => _TransportLimits;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _TransportLimits = value.Clone();
            }
        }

        /// <summary>
        /// Gets the settings for reading PROXY protocol headers on every TCP listener, or <c>null</c>, the default, when the
        /// server reads none.
        /// </summary>
        public RpcProxyProtocolOptions? ProxyProtocol { get; init; }

        internal RpcConnectionGate ConnectionGate
        {
            get
            {
                if (_ConnectionGate is null)
                {
                    System.Threading.Interlocked.CompareExchange(ref _ConnectionGate, new RpcConnectionGate(MaximumConnections), null);
                }

                return _ConnectionGate!;
            }
        }

        internal TimeSpan SessionListenerMinimumIdleTimeout { get; private set; } = TimeSpan.FromMinutes(5);

        internal int SessionListenerMinimumRecordLength { get; private set; } = RpcServerLimits.DefaultMaximumRecordLength;

        /// <summary>
        /// Gets or sets the NFSv4.0 lease time. The application sets it from its options before it starts the NFSv4.0 host, which
        /// reads it here because the host is started through a contract that carries only the address and the port.
        /// </summary>
        internal TimeSpan Nfs40LeaseTime { get; set; } = TimeSpan.FromSeconds(OpenNfsServerApplicationOptions.DefaultNfs40LeaseTimeSeconds);

        /// <summary>
        /// Raises the session listener minimums to what the lease time and the maximum I/O size need.
        /// </summary>
        /// <param name="leaseTime">The NFSv4.1 lease time.</param>
        /// <param name="maximumIoSize">The largest READ or WRITE.</param>
        internal void SetSessionListenerMinimums(TimeSpan leaseTime, int maximumIoSize)
        {
            // NFSv4.1 and NFSv4.2 clients keep idle connections between lease renewals (RFC 8881 2.10.11), and a session's
            // largest READ or WRITE must fit in one record.
            TimeSpan fourLeases = TimeSpan.FromTicks(leaseTime.Ticks * 4L);
            SessionListenerMinimumIdleTimeout = fourLeases > TimeSpan.FromMinutes(5) ? fourLeases : TimeSpan.FromMinutes(5);
            SessionListenerMinimumRecordLength = (int)Math.Min(RpcServerLimits.MaximumMaximumRecordLength, (long)maximumIoSize + RpcServerLimits.RecordOverheadAllowance);
        }

        internal RpcServerConnectionOptions CreateConnectionOptions(
            string listenerName,
            OpenNfsListeners listener,
            TimeSpan minimumIdleTimeout,
            int minimumRecordLength)
        {
            // A READ reply or WRITE call of MaximumIoSize bytes must fit in one record on every listener (RFC 1813 3.3.19,
            // RFC 7530 18.22), so the record limit never falls below it.
            long ioRecordLength = (long)MaximumIoSize + RpcServerLimits.RecordOverheadAllowance;
            int ioMinimum = (int)Math.Min(RpcServerLimits.MaximumMaximumRecordLength, ioRecordLength);
            if (ioMinimum > minimumRecordLength)
            {
                minimumRecordLength = ioMinimum;
            }

            return RpcServerConnectionOptions.Create(
                listenerName,
                Tls,
                IsTlsRequired(listener),
                _TransportLimits,
                ConnectionGate,
                minimumIdleTimeout,
                minimumRecordLength,
                _RpcSecGssFilter,
                ProxyProtocol);
        }

        /// <summary>
        /// Gets the export provider associated with the settings.
        /// </summary>
        public INfsExportProvider ExportProvider { get; }

        /// <summary>
        /// Gets the mount-authorization contract associated with the settings.
        /// </summary>
        public INfsMountAuthorization MountAuthorization { get; }

        /// <summary>
        /// Gets the filehandle provider associated with the settings.
        /// </summary>
        public IFileHandleProvider FileHandleProvider { get; }

        /// <summary>
        /// Gets the secret the default <see cref="FileHandles.IntrinsicHandleProvider"/> authenticates its filehandles with
        /// (HMAC-SHA256, see <c>docs/filehandles.md</c>), or an empty value when a filehandle provider was configured, which
        /// then keeps its own secret. Set it to a secret kept with the server's other state so that handles stay valid
        /// across restarts, and to the same secret on every node of a cluster behind a load balancer.
        /// <see cref="OpenNfsServerBuilder.UseFileHandleSecretFile"/> loads or creates such a secret.
        /// Default value: a random secret of <see cref="FileHandles.IntrinsicHandleProvider.GeneratedSecretLengthBytes"/>
        /// bytes per settings instance, so handles are stale after a restart.
        /// Minimum length: <see cref="FileHandles.IntrinsicHandleProvider.MinimumSecretLengthBytes"/> bytes.
        /// Maximum length: <see cref="FileHandles.IntrinsicHandleProvider.MaximumSecretLengthBytes"/> bytes.
        /// The settings keep their own copy.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when set to a value of an unsupported length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on settings with a configured filehandle provider.</exception>
        public ReadOnlyMemory<byte> FileHandleSecret
        {
            get
            {
                return _DefaultFileHandleSecret is null
                    ? ReadOnlyMemory<byte>.Empty
                    : new ReadOnlyMemory<byte>((byte[])_DefaultFileHandleSecret.Secret.Clone());
            }

            init
            {
                ApplyFileHandleSecret(value.ToArray());
            }
        }

        /// <summary>
        /// Gets the optional capability catalog associated with the settings.
        /// </summary>
        public NfsServerCapabilities Capabilities { get; }

        /// <summary>
        /// Gets the optional RPCSEC_GSS mechanism. When non-null, inbound calls arriving with
        /// <c>auth_flavor.RPCSEC_GSS</c> credentials are routed through this mechanism for context
        /// establishment, MIC verification, and (for the privacy service) Wrap / Unwrap.
        /// </summary>
        public IRpcSecGssMechanism? RpcSecGssMechanism { get; }

        /// <summary>
        /// Gets the RPCSEC_GSS authenticator. Always non-null. When no mechanism is registered, the
        /// authenticator surfaces <see cref="OpenNFS.Rpc.Generated.auth_stat.AUTH_TOOWEAK"/> for any
        /// inbound RPCSEC_GSS credential.
        /// </summary>
        public RpcSecGssAuthenticator RpcSecGssAuthenticator => _RpcSecGssAuthenticator;

        /// <summary>
        /// Gets the RPCSEC_GSS limits every listener applies: the sequence window and the number of contexts kept (see
        /// <see cref="RpcSecGssServerOptions"/> for defaults and ranges). Reading returns a copy; the settings keep their own
        /// values, and setting them starts a new, empty context store.
        /// Default: a new <see cref="RpcSecGssServerOptions"/>. Never null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public RpcSecGssServerOptions RpcSecGssOptions
        {
            get => new RpcSecGssServerOptions { SequenceWindowSize = _RpcSecGssWindow, MaximumContexts = _RpcSecGssMaximumContexts };
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _RpcSecGssWindow = value.SequenceWindowSize;
                _RpcSecGssMaximumContexts = value.MaximumContexts;
                BuildRpcSecGss();
            }
        }

        /// <summary>
        /// Gets a value indicating whether RPCSEC_GSS is offered: a mechanism is registered that can work on this runtime, so
        /// SECINFO, SECINFO_NO_NAME and the MOUNT reply list the Kerberos V5 pseudo-flavors (RFC 2623 Section 2.2 and
        /// Section 4.2).
        /// </summary>
        internal bool OffersRpcSecGss => UsableRpcSecGssMechanism is not null;

        /// <summary>
        /// Gets the registered mechanism, or null when none is registered or it is <see cref="OpenNfsKerberosMechanism"/> on
        /// a runtime where <see cref="OpenNfsKerberosMechanism.IsPlatformSupported"/> is false.
        /// </summary>
        private IRpcSecGssMechanism? UsableRpcSecGssMechanism =>
            RpcSecGssMechanism is OpenNfsKerberosMechanism && !OpenNfsKerberosMechanism.IsPlatformSupported ? null : RpcSecGssMechanism;

        internal RpcSecGssServerFilter RpcSecGssFilter => _RpcSecGssFilter;

        private void BuildRpcSecGss()
        {
            _RpcSecGssAuthenticator = new RpcSecGssAuthenticator(
                new RpcSecGssInMemoryContextStore(_RpcSecGssMaximumContexts),
                UsableRpcSecGssMechanism is not null,
                _RpcSecGssWindow);
            _RpcSecGssFilter = new RpcSecGssServerFilter(_RpcSecGssAuthenticator, UsableRpcSecGssMechanism);
        }

        /// <summary>
        /// Gets the NFSv4.1 server owner and server scope returned by EXCHANGE_ID (RFC 8881 Section 2.10.4 and Section 2.10.5).
        /// Default value: <see cref="OpenNfsServerIdentity.FromServerName"/> applied to <see cref="ServerName"/>.
        /// Never null.
        /// </summary>
        public OpenNfsServerIdentity ServerIdentity
        {
            get
            {
                return _ServerIdentity ??= OpenNfsServerIdentity.FromServerName(ServerName);
            }
        }

        /// <summary>
        /// Gets the provider of the write verifier returned by WRITE and COMMIT for NFSv3, NFSv4.0, and NFSv4.1 and later.
        /// Default value: a new <see cref="RandomNfsWriteVerifierProvider"/> per settings instance.
        /// Never null.
        /// </summary>
        public INfsWriteVerifierProvider WriteVerifierProvider { get; private set; } = new RandomNfsWriteVerifierProvider();

        /// <summary>
        /// Gets the RPC-with-TLS server options (RFC 9289), or null when TLS is not configured. When set, every TCP listener
        /// answers the AUTH_TLS probe with STARTTLS and upgrades the connection in place.
        /// Default value: null.
        /// </summary>
        public RpcTlsServerOptions? Tls { get; private set; }

        /// <summary>
        /// Gets the listeners that refuse RPC calls made before the connection upgrades to TLS. Such calls are rejected with
        /// <c>AUTH_ERROR</c> and <c>AUTH_TOOWEAK</c>; only the AUTH_TLS probe is answered in cleartext.
        /// Default value: <see cref="OpenNfsListeners.None"/>. Requires <see cref="Tls"/> when not <see cref="OpenNfsListeners.None"/>.
        /// </summary>
        public OpenNfsListeners TlsRequiredListeners { get; private set; }

        internal OpenNfsServerSettings ApplyTlsOptions(RpcTlsServerOptions? tls, OpenNfsListeners requiredListeners)
        {
            if (requiredListeners != OpenNfsListeners.None && tls is null)
            {
                throw new ArgumentException(
                    "Listeners '" + requiredListeners + "' require RPC-with-TLS, but no TLS server options were configured.",
                    nameof(requiredListeners));
            }

            Tls = tls;
            TlsRequiredListeners = requiredListeners;
            return this;
        }

        internal OpenNfsServerSettings ApplyFileHandleSecret(byte[]? secret)
        {
            if (secret is null)
            {
                return this;
            }

            FileHandles.IntrinsicHandleProvider.ValidateSecret(secret, nameof(FileHandleSecret));
            if (_DefaultFileHandleSecret is null)
            {
                throw new InvalidOperationException(
                    "A filehandle secret applies to the default IntrinsicHandleProvider only; this server uses the configured provider '"
                    + FileHandleProvider.GetType().FullName + "', which keeps its own secret.");
            }

            _DefaultFileHandleSecret.Replace((byte[])secret.Clone());
            return this;
        }

        internal bool IsTlsRequired(OpenNfsListeners listener)
        {
            return Tls is not null && (TlsRequiredListeners & listener) != 0;
        }

        internal OpenNfsServerSettings ApplyIdentityOptions(OpenNfsServerIdentity? serverIdentity, INfsWriteVerifierProvider? writeVerifierProvider)
        {
            if (serverIdentity is not null)
            {
                _ServerIdentity = serverIdentity;
            }

            if (writeVerifierProvider is not null)
            {
                WriteVerifierProvider = writeVerifierProvider;
            }

            return this;
        }

        internal byte[] GetWriteVerifierBytes()
        {
            byte[]? verifier = WriteVerifierProvider.GetWriteVerifier();
            if (verifier is null || verifier.Length != RandomNfsWriteVerifierProvider.VerifierLength)
            {
                throw new InvalidOperationException(
                    "The write verifier provider '" + WriteVerifierProvider.GetType().FullName + "' returned "
                    + (verifier is null ? "null" : verifier.Length + " bytes")
                    + "; a write verifier must contain exactly " + RandomNfsWriteVerifierProvider.VerifierLength + " bytes.");
            }

            return (byte[])verifier.Clone();
        }
    }
}
