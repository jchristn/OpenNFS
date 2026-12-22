namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A server client record (RFC 8881 Section 18.35.4): owner, verifier, principal, client ID and
    /// confirmation, plus the per-client CREATE_SESSION slot, lease and locking state.
    /// </summary>
    internal sealed class Nfs41ClientRecord
    {
        internal Nfs41ClientRecord(ulong clientId, byte[] ownerId, byte[] verifier, string principal, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(ownerId);
            ArgumentNullException.ThrowIfNull(verifier);
            ArgumentNullException.ThrowIfNull(principal);
            ClientId = clientId;
            OwnerId = ownerId;
            OwnerKey = Convert.ToHexString(ownerId);
            Verifier = verifier;
            Principal = principal;
            LeaseRenewedUtc = now;
            CreatedUtc = now;
        }

        internal ulong ClientId { get; }

        internal byte[] OwnerId { get; }

        internal string OwnerKey { get; }

        internal byte[] Verifier { get; }

        internal string Principal { get; }

        internal bool Confirmed { get; set; }

        internal DateTimeOffset CreatedUtc { get; }

        internal DateTimeOffset LeaseRenewedUtc { get; set; }

        internal int ActiveCompounds { get; set; }

        /// <summary>The CREATE_SESSION slot sequence ID (RFC 8881 18.36.4).</summary>
        internal uint CreateSessionSequence { get; set; }

        /// <summary>The encoded cached CREATE_SESSION4res for the CREATE_SESSION slot, or null for the contrived SEQ_MISORDERED entry.</summary>
        internal byte[]? CachedCreateSession { get; set; }

        internal uint ExchangeFlags { get; set; }

        internal bool ReclaimComplete { get; set; }

        /// <summary>True when the client may reclaim state during the current grace period.</summary>
        internal bool MayReclaim { get; set; }

        /// <summary>Pending SEQ4_STATUS revocation bits, cleared by FREE_STATEID of the revoked stateids.</summary>
        internal uint RevocationFlags { get; set; }

        /// <summary>Gets or sets the client's key in the shared state store; set when the client ID is confirmed.</summary>
        internal string? StoreKey { get; set; }

        /// <summary>Gets or sets the lease expiry last written to the shared state store, or null before the first write.</summary>
        internal DateTimeOffset? StoreExpiresUtc { get; set; }

        internal Dictionary<string, Nfs41SessionRecord> Sessions { get; } = new Dictionary<string, Nfs41SessionRecord>(StringComparer.Ordinal);

        internal Dictionary<string, Nfs41OpenOwnerRecord> OpenOwners { get; } = new Dictionary<string, Nfs41OpenOwnerRecord>(StringComparer.Ordinal);

        internal Dictionary<string, Nfs41LockOwnerRecord> LockOwners { get; } = new Dictionary<string, Nfs41LockOwnerRecord>(StringComparer.Ordinal);

        internal Dictionary<string, Nfs41StateRecord> States { get; } = new Dictionary<string, Nfs41StateRecord>(StringComparer.Ordinal);

        internal bool HasState => States.Count > 0;
    }
}
