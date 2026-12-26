namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Collections.Generic;
    using System.Net;

    /// <summary>
    /// Settings for reading the PROXY protocol (versions 1 and 2) on TCP listeners, so that a server behind a layer 4 load
    /// balancer sees the address of the client instead of the load balancer's.
    /// </summary>
    /// <remarks>
    /// The header is read only from peers in <see cref="TrustedNetworks"/>, since whoever sends it chooses the address
    /// that export rules, lock owners and logs see. A connection from any other peer is served as it is, and a header on
    /// it is garbage that closes it. The protocol does not cover UDP.
    /// </remarks>
    public sealed class RpcProxyProtocolOptions
    {
        /// <summary>
        /// The default <see cref="HeaderTimeout"/>, 5 seconds.
        /// </summary>
        public static readonly TimeSpan DefaultHeaderTimeout = TimeSpan.FromSeconds(5);

        private readonly IReadOnlyList<IPNetwork> _TrustedNetworks = Array.Empty<IPNetwork>();
        private readonly TimeSpan _HeaderTimeout = DefaultHeaderTimeout;

        /// <summary>
        /// Gets the networks of the load balancers whose header is believed. Default value: empty, which trusts no one. List the
        /// load balancers themselves; a wider network lets every host in it pose as any client.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public IReadOnlyList<IPNetwork> TrustedNetworks
        {
            get => _TrustedNetworks;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                _TrustedNetworks = new List<IPNetwork>(value).AsReadOnly();
            }
        }

        /// <summary>
        /// Gets how long a trusted peer may take to send the whole header before the connection is closed. Default value: 5
        /// seconds. Range: more than zero, at most 1 minute.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the range.</exception>
        public TimeSpan HeaderTimeout
        {
            get => _HeaderTimeout;
            init
            {
                if (value <= TimeSpan.Zero || value > TimeSpan.FromMinutes(1))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The header timeout must be greater than zero and at most one minute.");
                }

                _HeaderTimeout = value;
            }
        }

        /// <summary>
        /// Gets a value indicating whether a connection from a trusted peer may do without the header; it is then served
        /// with the peer's own address. Default value: false, as the specification asks. The two cannot be confused: no RPC
        /// record this library accepts begins with the first byte of a header.
        /// </summary>
        public bool AllowMissingHeader { get; init; }

        internal bool Trusts(IPAddress? address)
        {
            if (address is null)
            {
                return false;
            }

            IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            for (int index = 0; index < _TrustedNetworks.Count; index++)
            {
                if (_TrustedNetworks[index].Contains(plain))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
