namespace OpenNFS.Server.State
{
    using System;
    using System.Net;
    using System.Net.Sockets;

    /// <summary>
    /// An NFSv3 client that took a lock (NLM) through a server instance and has to be told when that instance loses its lock
    /// state, so it reclaims its locks (NSM, X/Open XNFS Chapter 11). It is the counterpart of a file in the <c>sm</c>
    /// directory of a Linux server's <c>rpc.statd</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="InstanceId"/>, <see cref="ClientName"/>, <see cref="ClientAddress"/>, and <see cref="ServerAddress"/>
    /// together identify a record (<see cref="IsSameClient"/>). Instances of this type are immutable and safe to share
    /// across threads.
    /// </remarks>
    public sealed class NfsStateMonitoredClient
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateMonitoredClient"/> class.
        /// </summary>
        /// <param name="instanceId">The instance the client locks through.</param>
        /// <param name="clientName">The NLM caller name of the client.</param>
        /// <param name="clientAddress">The IP address the client calls from, which the notification is sent to.</param>
        /// <param name="serverAddress">The IP address the client reached the server at, or null when it is not known.</param>
        /// <param name="clientState">The NSM state number the client sent with its lock.</param>
        /// <param name="recordedUtc">When the record was made or last refreshed.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is empty or an address is not an IP address.</exception>
        public NfsStateMonitoredClient(
            string instanceId,
            string clientName,
            string clientAddress,
            string? serverAddress,
            int clientState,
            DateTimeOffset recordedUtc)
        {
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            ClientName = NfsStateGuard.RequireText(clientName, nameof(clientName));
            ClientAddress = Normalize(clientAddress, nameof(clientAddress));
            ServerAddress = serverAddress is null ? null : Normalize(serverAddress, nameof(serverAddress));
            ClientState = clientState;
            RecordedUtc = recordedUtc;
        }

        /// <summary>
        /// Gets the instance the client locks through.
        /// </summary>
        public string InstanceId { get; }

        /// <summary>
        /// Gets the NLM caller name of the client (for Linux, its node name).
        /// </summary>
        public string ClientName { get; }

        /// <summary>
        /// Gets the IP address the client calls from.
        /// </summary>
        public string ClientAddress { get; }

        /// <summary>
        /// Gets the IP address the client reached the server at, or null when it is not known. A client knows the server it
        /// monitors by the name or address it mounted, so behind a load balancer this must be the balancer's address, or
        /// <see cref="NfsStatusNotifierSettings.ServerNames"/> must name it.
        /// </summary>
        public string? ServerAddress { get; }

        /// <summary>
        /// Gets the NSM state number the client sent with its lock. Odd while the client is up.
        /// </summary>
        public int ClientState { get; }

        /// <summary>
        /// Gets when the record was made or last refreshed.
        /// </summary>
        public DateTimeOffset RecordedUtc { get; }

        /// <summary>
        /// Returns true when both records name the same client of the same instance, whatever their state and time.
        /// </summary>
        /// <param name="other">The other record.</param>
        /// <returns>True when a store keeps only one of them.</returns>
        public bool IsSameClient(NfsStateMonitoredClient? other)
        {
            return other is not null
                && string.Equals(InstanceId, other.InstanceId, StringComparison.Ordinal)
                && string.Equals(ClientName, other.ClientName, StringComparison.Ordinal)
                && string.Equals(ClientAddress, other.ClientAddress, StringComparison.Ordinal)
                && string.Equals(ServerAddress, other.ServerAddress, StringComparison.Ordinal);
        }

        internal string Key => InstanceId + "\n" + ClientName + "\n" + ClientAddress + "\n" + ServerAddress;

        internal static string Format(IPAddress address)
        {
            IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            if (plain.AddressFamily == AddressFamily.InterNetworkV6 && plain.ScopeId != 0 && !plain.IsIPv6LinkLocal)
            {
                plain = new IPAddress(plain.GetAddressBytes());
            }

            return plain.ToString();
        }

        private static string Normalize(string? address, string parameterName)
        {
            if (!IPAddress.TryParse(address, out IPAddress? parsed))
            {
                throw new ArgumentException("The state-store field '" + parameterName + "' must contain an IP address.", parameterName);
            }

            return Format(parsed);
        }
    }
}
