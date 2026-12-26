namespace OpenNFS.Server
{
    using System;

    /// <summary>
    /// Configures the public runnable server-application surface.
    /// </summary>
    public sealed class OpenNfsServerApplicationOptions
    {
        /// <summary>
        /// The default for <see cref="Nfs41LeaseTimeSeconds"/>: 90 seconds.
        /// </summary>
        public const int DefaultNfs41LeaseTimeSeconds = 90;

        /// <summary>
        /// The default <see cref="Nfs40LeaseTimeSeconds"/>.
        /// </summary>
        public const int DefaultNfs40LeaseTimeSeconds = 300;

        /// <summary>
        /// The default for <see cref="Nfs41GracePeriodSeconds"/>: no grace period.
        /// </summary>
        public const int DefaultNfs41GracePeriodSeconds = 0;

        private int _Nfs40LeaseTimeSeconds = DefaultNfs40LeaseTimeSeconds;
        private int _Nfs41LeaseTimeSeconds = DefaultNfs41LeaseTimeSeconds;
        private int _Nfs41GracePeriodSeconds = DefaultNfs41GracePeriodSeconds;
        private int _Nfs41MaximumIoSize = 1024 * 1024;
        private string _Nfs41ImplementationDomain = "opennfs";
        private string _Nfs41ImplementationName = "OpenNFS NFSv4.1 server";

        /// <summary>
        /// Gets or sets a value indicating whether the NFSv3-era listener surface should be started.
        /// </summary>
        public bool EnableNfsV3 { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether the NFSv4.0 listener surface should be started.
        /// </summary>
        public bool EnableNfs40 { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether the NFSv4.1 listener surface should be started.
        /// </summary>
        public bool EnableNfs41 { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the NFSv4.2 listener surface should be started.
        /// </summary>
        public bool EnableNfs42 { get; set; }

        /// <summary>
        /// Gets or sets the listener bind address.
        /// Default value: <c>0.0.0.0</c>.
        /// </summary>
        public string ListenerAddress { get; set; } = "0.0.0.0";

        /// <summary>
        /// Gets or sets the MOUNT v3 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>20048</c>.
        /// </summary>
        public int MountPort { get; set; } = 20048;

        /// <summary>
        /// Gets or sets the NFSv3 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>2049</c>.
        /// </summary>
        public int NfsPort { get; set; } = 2049;

        /// <summary>
        /// Gets or sets the NLM v4 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>0</c>.
        /// </summary>
        public int NlmPort { get; set; }

        /// <summary>
        /// Gets or sets the NSM TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>0</c>.
        /// </summary>
        public int NsmPort { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether NSM is served over UDP too, on the same port number as over TCP
        /// (<see cref="NsmPort"/>). A Linux client that restarted says so with SM_NOTIFY over UDP only; the server then
        /// releases the locks the client held before.
        /// Default value: <c>false</c>.
        /// </summary>
        public bool EnableNsmUdp { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the application answers rpcbind (RFC 1833: portmap version 2, rpcbind
        /// versions 3 and 4) on <see cref="RpcBindPort"/>, over TCP and UDP, for the programs it serves. Linux NFSv3 clients
        /// need one: the mount command finds MOUNT through it, and the kernel's lock manager finds NLM through it.
        /// Leave it off when the machine runs an rpcbind of its own.
        /// Default value: <c>false</c>.
        /// </summary>
        /// <remarks>
        /// Registration calls (SET and UNSET) are refused. The port is normally privileged: a Linux process needs
        /// <c>CAP_NET_BIND_SERVICE</c> to open it. An answer over UDP leaves with the address the operating system chooses, so
        /// on a machine with several addresses clients should use TCP, as they do for a <c>proto=tcp</c> mount.
        /// </remarks>
        public bool EnableRpcBind { get; set; }

        /// <summary>
        /// Gets or sets the rpcbind port, used when <see cref="EnableRpcBind"/> is true. Clients look for it at 111.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>111</c>.
        /// </summary>
        public int RpcBindPort { get; set; } = 111;

        /// <summary>
        /// Gets or sets the NFSv4.0 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>3049</c>.
        /// </summary>
        public int Nfs40Port { get; set; } = 3049;

        /// <summary>
        /// Gets or sets the NFSv4.1 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>4049</c>.
        /// </summary>
        public int Nfs41Port { get; set; } = 4049;

        /// <summary>
        /// Gets or sets the NFSv4.2 TCP port.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>5049</c>.
        /// </summary>
        public int Nfs42Port { get; set; } = 5049;

        /// <summary>
        /// Gets or sets a value indicating whether NFSv3 and every enabled NFSv4 minor version are served on one listener,
        /// <see cref="SingleNfsPort"/>, instead of one listener per version.
        /// </summary>
        /// <remarks>
        /// The single listener dispatches on the RPC program version (RFC 5531 Section 9: a version that is not enabled gets
        /// <c>PROG_MISMATCH</c> with the lowest and highest enabled versions) and, for version 4, on the COMPOUND minor version
        /// (RFC 7530 Section 16.2.3 and RFC 8881 Section 2.7 and Section 16.2.3: a minor version that is not enabled gets
        /// <c>NFS4ERR_MINOR_VERS_MISMATCH</c>, which is how clients negotiate down). <see cref="EnableNfsV3"/>,
        /// <see cref="EnableNfs40"/>, <see cref="EnableNfs41"/>, and <see cref="EnableNfs42"/> decide what is served.
        /// MOUNT, NLM, and NSM keep their own programs and ports. <see cref="NfsPort"/>, <see cref="Nfs40Port"/>,
        /// <see cref="Nfs41Port"/>, and <see cref="Nfs42Port"/> are ignored in this mode.
        /// Default value: <c>false</c>.
        /// </remarks>
        public bool UseSingleNfsPort { get; set; }

        /// <summary>
        /// Gets or sets the TCP port of the single NFS listener used when <see cref="UseSingleNfsPort"/> is true.
        /// Use <c>0</c> for an ephemeral port.
        /// Default value: <c>2049</c>. Minimum value: <c>0</c>. Maximum value: <c>65535</c>.
        /// </summary>
        public int SingleNfsPort { get; set; } = 2049;

        /// <summary>
        /// Gets or sets the NFSv4.0 lease time in seconds (RFC 7530 Section 9.5), reported in the lease_time attribute.
        /// A client that renews nothing for longer than this loses its client ID and all its state. In a cluster whose
        /// instances share a state store, give every instance the same value.
        /// Range: 10 to 3600. Default value: <c>300</c>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the range.</exception>
        public int Nfs40LeaseTimeSeconds
        {
            get => _Nfs40LeaseTimeSeconds;
            set
            {
                if (value < 10 || value > 3600)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The NFSv4.0 lease time must be between 10 and 3600 seconds.");
                }

                _Nfs40LeaseTimeSeconds = value;
            }
        }

        /// <summary>
        /// Gets or sets the NFSv4.1 lease time in seconds (RFC 8881 Section 8.3), reported in the lease_time attribute.
        /// A client that sends no SEQUENCE for longer than this loses its client ID and all its state.
        /// Range: 10 to 3600. Default value: <c>90</c>.
        /// </summary>
        public int Nfs41LeaseTimeSeconds
        {
            get => _Nfs41LeaseTimeSeconds;
            set
            {
                if (value < 10 || value > 3600)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The NFSv4.1 lease time must be between 10 and 3600 seconds.");
                }

                _Nfs41LeaseTimeSeconds = value;
            }
        }

        /// <summary>
        /// Gets or sets the NFSv4.1 grace period in seconds that follows server start (RFC 8881 Section 8.4.2).
        /// During grace, non-reclaim OPEN and LOCK return NFS4ERR_GRACE. A single instance keeps no state across restarts,
        /// so there is nothing to reclaim and the default is no grace period. A grace period recorded in the shared state
        /// store (<c>NfsStateSettings.Store</c>, see docs/clustering.md) applies in addition to this one.
        /// Range: 0 to 3600. Default value: <c>0</c>.
        /// </summary>
        public int Nfs41GracePeriodSeconds
        {
            get => _Nfs41GracePeriodSeconds;
            set
            {
                if (value < 0 || value > 3600)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The NFSv4.1 grace period must be between 0 and 3600 seconds.");
                }

                _Nfs41GracePeriodSeconds = value;
            }
        }

        /// <summary>
        /// Gets or sets the largest READ and WRITE the NFSv4.1 server advertises in the maxread and maxwrite attributes, in bytes.
        /// Range: 4096 to 16777216. Default value: <c>1048576</c>.
        /// </summary>
        public int Nfs41MaximumIoSize
        {
            get => _Nfs41MaximumIoSize;
            set
            {
                if (value < 4096 || value > 16 * 1024 * 1024)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The NFSv4.1 maximum I/O size must be between 4096 and 16777216 bytes.");
                }

                _Nfs41MaximumIoSize = value;
            }
        }

        /// <summary>
        /// Gets or sets the implementation domain the NFSv4.1 server reports in EXCHANGE_ID eir_server_impl_id (RFC 8881 18.35.3).
        /// Default value: <c>opennfs</c>.
        /// </summary>
        public string Nfs41ImplementationDomain
        {
            get => _Nfs41ImplementationDomain;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _Nfs41ImplementationDomain = value;
            }
        }

        /// <summary>
        /// Gets or sets the implementation name the NFSv4.1 server reports in EXCHANGE_ID eir_server_impl_id (RFC 8881 18.35.3).
        /// Default value: <c>OpenNFS NFSv4.1 server</c>.
        /// </summary>
        public string Nfs41ImplementationName
        {
            get => _Nfs41ImplementationName;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _Nfs41ImplementationName = value;
            }
        }

        internal OpenNfsServerApplicationOptions Clone()
        {
            return new OpenNfsServerApplicationOptions
            {
                EnableNfsV3 = EnableNfsV3,
                EnableNfs40 = EnableNfs40,
                EnableNfs41 = EnableNfs41,
                EnableNfs42 = EnableNfs42,
                ListenerAddress = ListenerAddress,
                MountPort = MountPort,
                NfsPort = NfsPort,
                NlmPort = NlmPort,
                NsmPort = NsmPort,
                EnableNsmUdp = EnableNsmUdp,
                EnableRpcBind = EnableRpcBind,
                RpcBindPort = RpcBindPort,
                Nfs40Port = Nfs40Port,
                Nfs41Port = Nfs41Port,
                Nfs42Port = Nfs42Port,
                UseSingleNfsPort = UseSingleNfsPort,
                SingleNfsPort = SingleNfsPort,
                Nfs40LeaseTimeSeconds = Nfs40LeaseTimeSeconds,
                Nfs41LeaseTimeSeconds = Nfs41LeaseTimeSeconds,
                Nfs41GracePeriodSeconds = Nfs41GracePeriodSeconds,
                Nfs41MaximumIoSize = Nfs41MaximumIoSize,
                Nfs41ImplementationDomain = Nfs41ImplementationDomain,
                Nfs41ImplementationName = Nfs41ImplementationName,
            };
        }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(ListenerAddress))
            {
                throw new ArgumentException("The listener address must contain a non-empty value.", nameof(ListenerAddress));
            }

            if (!EnableNfsV3 && !EnableNfs40 && !EnableNfs41 && !EnableNfs42)
            {
                throw new InvalidOperationException("At least one server protocol surface must be enabled.");
            }

            ValidatePort(MountPort, nameof(MountPort));
            ValidatePort(NfsPort, nameof(NfsPort));
            ValidatePort(NlmPort, nameof(NlmPort));
            ValidatePort(NsmPort, nameof(NsmPort));
            ValidatePort(RpcBindPort, nameof(RpcBindPort));
            ValidatePort(Nfs40Port, nameof(Nfs40Port));
            ValidatePort(Nfs41Port, nameof(Nfs41Port));
            ValidatePort(Nfs42Port, nameof(Nfs42Port));
            ValidatePort(SingleNfsPort, nameof(SingleNfsPort));
        }

        private static void ValidatePort(int port, string propertyName)
        {
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(propertyName, port, "The configured port must be between 0 and 65535.");
            }
        }
    }
}
