namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// A client record in an <see cref="INfsStateStore"/>: which instance owns the client's state and when its lease ends.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateClient
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateClient"/> class.
        /// </summary>
        /// <param name="clientKey">Unique key of this client registration. Every open, lock, lock owner, and delegation names its client by this key.</param>
        /// <param name="identity">
        /// Stable client identity supplied by the client (for NFSv4.0 the <c>nfs_client_id4.id</c> string, prefixed with
        /// <c>nfs4.0:</c>). Reclaim records are keyed by this value, so a client that fails over to another instance and
        /// registers there with the same identity can reclaim what it held.
        /// </param>
        /// <param name="instanceId">Identifier of the server instance that owns this client's state.</param>
        /// <param name="protocol">Short protocol tag, for example <c>nfs4.0</c>.</param>
        /// <param name="expiresUtc">
        /// When the client's lease ends; null for clients without a lease (NLM). After this time the client's records
        /// no longer count in conflict checks, are not captured for reclaim, and may be removed.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace.</exception>
        public NfsStateClient(string clientKey, string identity, string instanceId, string protocol, DateTimeOffset? expiresUtc)
        {
            ClientKey = NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            Identity = NfsStateGuard.RequireText(identity, nameof(identity));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            Protocol = NfsStateGuard.RequireText(protocol, nameof(protocol));
            ExpiresUtc = expiresUtc;
        }

        /// <summary>
        /// Gets the unique key of this client registration.
        /// </summary>
        public string ClientKey { get; }

        /// <summary>
        /// Gets the stable client identity used to match reclaims.
        /// </summary>
        public string Identity { get; }

        /// <summary>
        /// Gets the identifier of the server instance that owns this client's state.
        /// </summary>
        public string InstanceId { get; }

        /// <summary>
        /// Gets the protocol tag of the registration.
        /// </summary>
        public string Protocol { get; }

        /// <summary>
        /// Gets when the client's lease ends, or null when the client has no lease.
        /// </summary>
        public DateTimeOffset? ExpiresUtc { get; }

        /// <summary>
        /// Returns true when the lease has ended at <paramref name="now"/>.
        /// </summary>
        /// <param name="now">The time to evaluate.</param>
        /// <returns>True when <see cref="ExpiresUtc"/> is set and not later than <paramref name="now"/>.</returns>
        public bool IsExpired(DateTimeOffset now)
        {
            return ExpiresUtc.HasValue && ExpiresUtc.Value <= now;
        }
    }
}
