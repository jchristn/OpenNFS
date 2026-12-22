namespace OpenNFS.Server
{
    using System;
    using System.Text;

    /// <summary>
    /// Identifies an NFSv4.1 server to clients through the <c>eir_server_owner</c> and <c>eir_server_scope</c>
    /// results of EXCHANGE_ID (RFC 8881 Section 2.5, Section 2.10.4, Section 2.10.5, and Section 18.35).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Clients compare these values across the network addresses they reach to decide whether two addresses lead to
    /// the same server, and which kind of trunking is allowed between them:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// The server scope (RFC 8881 Section 2.10.4) names a group of servers that coordinate their opaque identifiers
    /// (filehandles, server owner values), so that an identifier issued by one member is never mistaken by another
    /// member for a different object. Nodes of a cluster that share filehandles and state may share a scope.
    /// </description></item>
    /// <item><description>
    /// The server owner major ID (RFC 8881 Section 2.10.5) is shared only by servers that cooperate on locking state
    /// management. Two addresses returning the same scope and major ID allow client ID trunking between them.
    /// </description></item>
    /// <item><description>
    /// The server owner minor ID additionally identifies the server instance for session trunking. Two addresses
    /// returning the same scope, major ID, and minor ID are, for the client, the same server: it may bind connections to
    /// both addresses into one session. Nodes must therefore not share an owner major and minor pair unless they really
    /// are one server for trunking purposes (a single session table, a single reply cache).
    /// </description></item>
    /// </list>
    /// <para>
    /// The default identity, built by <see cref="FromServerName"/>, uses the UTF-8 bytes of the configured server name
    /// for both the major ID and the scope and a minor ID of <c>1</c>, which is the behavior of OpenNFS before this
    /// setting existed. This type is immutable and thread safe.
    /// </para>
    /// </remarks>
    public sealed class OpenNfsServerIdentity
    {
        /// <summary>
        /// The minimum length, in bytes, of the owner major ID and of the server scope.
        /// </summary>
        public const int MinimumLength = 1;

        /// <summary>
        /// The maximum length, in bytes, of the owner major ID and of the server scope: <c>NFS4_OPAQUE_LIMIT</c>
        /// (RFC 8881 Section 3.2 and the <c>server_owner4</c> and <c>eir_server_scope</c> definitions in Section 18.35.2).
        /// </summary>
        public const int MaximumLength = 1024;

        /// <summary>
        /// The owner minor ID used by <see cref="FromServerName"/>.
        /// </summary>
        public const ulong DefaultOwnerMinorId = 1;

        private readonly byte[] _OwnerMajorId;
        private readonly byte[] _Scope;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsServerIdentity"/> class.
        /// </summary>
        /// <param name="ownerMajorId">
        /// The <c>so_major_id</c> value. Must contain between <see cref="MinimumLength"/> and <see cref="MaximumLength"/> bytes.
        /// The value is copied.
        /// </param>
        /// <param name="ownerMinorId">The <c>so_minor_id</c> value. Any value is allowed.</param>
        /// <param name="scope">
        /// The <c>eir_server_scope</c> value. Must contain between <see cref="MinimumLength"/> and <see cref="MaximumLength"/> bytes.
        /// The value is copied.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="ownerMajorId"/> or <paramref name="scope"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a value is empty or longer than <see cref="MaximumLength"/> bytes.</exception>
        public OpenNfsServerIdentity(byte[] ownerMajorId, ulong ownerMinorId, byte[] scope)
        {
            ArgumentNullException.ThrowIfNull(ownerMajorId);
            ArgumentNullException.ThrowIfNull(scope);
            Validate(ownerMajorId, nameof(ownerMajorId), "server owner major ID");
            Validate(scope, nameof(scope), "server scope");

            _OwnerMajorId = (byte[])ownerMajorId.Clone();
            _Scope = (byte[])scope.Clone();
            OwnerMinorId = ownerMinorId;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsServerIdentity"/> class from text values, encoded as UTF-8.
        /// </summary>
        /// <param name="ownerMajorId">
        /// The <c>so_major_id</c> value. Its UTF-8 encoding must contain between <see cref="MinimumLength"/> and
        /// <see cref="MaximumLength"/> bytes.
        /// </param>
        /// <param name="ownerMinorId">The <c>so_minor_id</c> value. Any value is allowed.</param>
        /// <param name="scope">
        /// The <c>eir_server_scope</c> value. Its UTF-8 encoding must contain between <see cref="MinimumLength"/> and
        /// <see cref="MaximumLength"/> bytes.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="ownerMajorId"/> or <paramref name="scope"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when an encoded value is empty or longer than <see cref="MaximumLength"/> bytes.</exception>
        public OpenNfsServerIdentity(string ownerMajorId, ulong ownerMinorId, string scope)
            : this(
                Encoding.UTF8.GetBytes(ownerMajorId ?? throw new ArgumentNullException(nameof(ownerMajorId))),
                ownerMinorId,
                Encoding.UTF8.GetBytes(scope ?? throw new ArgumentNullException(nameof(scope))))
        {
        }

        /// <summary>
        /// Gets the <c>so_minor_id</c> value.
        /// </summary>
        public ulong OwnerMinorId { get; }

        /// <summary>
        /// Builds the default identity for a server name: the UTF-8 bytes of the name as both the owner major ID and the
        /// scope, and <see cref="DefaultOwnerMinorId"/> as the minor ID.
        /// </summary>
        /// <param name="serverName">The server name. When it is empty or whitespace, <c>OpenNFS</c> is used.</param>
        /// <returns>The default identity.</returns>
        /// <exception cref="ArgumentException">Thrown when the encoded name is longer than <see cref="MaximumLength"/> bytes.</exception>
        public static OpenNfsServerIdentity FromServerName(string? serverName)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(serverName) ? "OpenNFS" : serverName);
            return new OpenNfsServerIdentity(nameBytes, DefaultOwnerMinorId, nameBytes);
        }

        /// <summary>
        /// Gets a copy of the <c>so_major_id</c> value.
        /// </summary>
        /// <returns>A new array holding the owner major ID.</returns>
        public byte[] GetOwnerMajorId()
        {
            return (byte[])_OwnerMajorId.Clone();
        }

        /// <summary>
        /// Gets a copy of the <c>eir_server_scope</c> value.
        /// </summary>
        /// <returns>A new array holding the server scope.</returns>
        public byte[] GetScope()
        {
            return (byte[])_Scope.Clone();
        }

        private static void Validate(byte[] value, string parameterName, string description)
        {
            if (value.Length < MinimumLength || value.Length > MaximumLength)
            {
                throw new ArgumentException(
                    "The " + description + " must contain between " + MinimumLength + " and " + MaximumLength + " bytes, but "
                    + value.Length + " were supplied.",
                    parameterName);
            }
        }
    }
}
