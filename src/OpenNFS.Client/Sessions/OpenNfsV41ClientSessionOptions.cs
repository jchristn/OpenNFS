namespace OpenNFS.Client.Sessions
{
    using System;
    using System.Net;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Transport.Tls;

    /// <summary>
    /// Configures a single NFSv4.1 client session establishment.
    /// </summary>
    public sealed class OpenNfsV41ClientSessionOptions
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsV41ClientSessionOptions"/> class.
        /// </summary>
        /// <param name="endpoint">The server endpoint to connect to.</param>
        /// <param name="clientOwner">The RFC 8881 §2.4 client owner identity.</param>
        public OpenNfsV41ClientSessionOptions(IPEndPoint endpoint, OpenNfsV41ClientOwner clientOwner)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            ArgumentNullException.ThrowIfNull(clientOwner);

            Endpoint = endpoint;
            ClientOwner = clientOwner;
            RequestedSlots = 8;
            ConnectTimeout = TimeSpan.FromSeconds(15);
            CallTimeout = TimeSpan.FromSeconds(30);
            AuthenticationFlavor = OpenNfsAuthenticationFlavor.AuthSys;
            authSysCredentials = OpenNfsAuthSysCredentials.Default;
            AutoReconnect = false;
            MaximumReconnectAttempts = 1;
        }

        private OpenNfsAuthSysCredentials authSysCredentials;
        private int _MaximumReplyRecordLength = OpenNfsClientSettings.DefaultMaximumReplyRecordLength;

        /// <summary>
        /// Gets the server endpoint to connect to.
        /// </summary>
        public IPEndPoint Endpoint { get; }

        /// <summary>
        /// Gets the RFC 8881 §2.4 client owner identity.
        /// </summary>
        public OpenNfsV41ClientOwner ClientOwner { get; }

        /// <summary>
        /// Gets or sets the requested fore-channel slot count.
        /// </summary>
        /// <remarks>
        /// The server is allowed to negotiate this value down. The session uses the negotiated value
        /// returned in <c>CREATE_SESSION4resok.csr_fore_chan_attrs.ca_maxrequests</c>.
        /// </remarks>
        public uint RequestedSlots { get; set; }

        /// <summary>
        /// Gets or sets the timeout for the underlying TCP connection establishment.
        /// </summary>
        public TimeSpan ConnectTimeout { get; set; }

        /// <summary>
        /// Gets or sets the timeout for each individual COMPOUND call.
        /// </summary>
        public TimeSpan CallTimeout { get; set; }

        /// <summary>
        /// Gets or sets the RPC authentication flavor used for NFSv4.1 COMPOUND traffic.
        /// </summary>
        public OpenNfsAuthenticationFlavor AuthenticationFlavor { get; set; }

        /// <summary>
        /// Gets or sets the AUTH_SYS identity values used when <see cref="AuthenticationFlavor"/> is
        /// <see cref="OpenNfsAuthenticationFlavor.AuthSys"/>.
        /// </summary>
        public OpenNfsAuthSysCredentials AuthSysCredentials
        {
            get
            {
                return authSysCredentials;
            }

            set
            {
                authSysCredentials = value ?? throw new ArgumentNullException(nameof(value));
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the session should automatically reconnect and retry
        /// when a transport-level failure interrupts a <see cref="OpenNfsV41ClientSession.SendCompoundAsync"/>
        /// call.
        /// </summary>
        /// <remarks>
        /// Per RFC 8881 §8.6, retrying with the same slot id and sequence id is safe: the server's slot
        /// table treats the retry as a replay (returning the cached reply when caching was requested,
        /// or surfacing <c>NFS4ERR_RETRY_UNCACHED_REP</c> otherwise) or, when the original request never
        /// reached the server, processes it normally.
        /// </remarks>
        public bool AutoReconnect { get; set; }

        /// <summary>
        /// Gets or sets the maximum number of reconnect-and-retry attempts performed inside a single
        /// <see cref="OpenNfsV41ClientSession.SendCompoundAsync"/> call when <see cref="AutoReconnect"/>
        /// is enabled.
        /// </summary>
        public int MaximumReconnectAttempts { get; set; }

        /// <summary>
        /// Gets or sets the largest RPC reply record, in bytes, the session accepts on its connection (RFC 5531 Section 11:
        /// the sum of the fragment lengths of one record). A longer reply fails the call with an <see cref="System.IO.IOException"/>
        /// (<see cref="OpenNFS.Rpc.Transport.RpcRecordLimitException"/>) and closes the connection; reply buffers grow only as
        /// bytes arrive whatever the limit.
        /// Default value: <see cref="OpenNfsClientSettings.DefaultMaximumReplyRecordLength"/> (16842752).
        /// Minimum value: <see cref="OpenNfsClientSettings.MinimumReplyRecordLength"/> (4096). Maximum value: <see cref="int.MaxValue"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is below the minimum.</exception>
        public int MaximumReplyRecordLength
        {
            get
            {
                return _MaximumReplyRecordLength;
            }

            set
            {
                if (value < OpenNfsClientSettings.MinimumReplyRecordLength)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The maximum reply record length must be at least " + OpenNfsClientSettings.MinimumReplyRecordLength + " bytes.");
                }

                _MaximumReplyRecordLength = value;
            }
        }

        /// <summary>
        /// Gets or sets the RPC-with-TLS client options (RFC 9289). When set, every connection of the session, including
        /// reconnects, sends the AUTH_TLS probe and upgrades to TLS 1.3 before EXCHANGE_ID or BIND_CONN_TO_SESSION.
        /// Default value: null (cleartext).
        /// </summary>
        public RpcTlsClientOptions? Tls { get; set; }

        /// <summary>
        /// Gets or sets whether <see cref="OpenNfsV41ClientSession.EstablishAsync"/> sends a global
        /// <c>RECLAIM_COMPLETE</c> (rca_one_fs FALSE) right after <c>CREATE_SESSION</c>. RFC 8881 Section 18.51.3
        /// requires a client to send it before any non-reclaim locking operation; a compliant server answers OPEN,
        /// LOCK and other state-creating operations with <c>NFS4ERR_GRACE</c> until it has. A client that has no
        /// state to reclaim enables this; one that reclaims calls
        /// <see cref="OpenNfsV41ClientSession.ReclaimCompleteAsync"/> after reclaiming. An
        /// <c>NFS4ERR_COMPLETE_ALREADY</c> answer is treated as success.
        /// Default value: false (the earlier behavior).
        /// </summary>
        public bool ReclaimCompleteOnEstablish { get; set; }
    }
}
