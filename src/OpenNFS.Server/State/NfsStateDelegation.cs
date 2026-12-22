namespace OpenNFS.Server.State
{
    using System;
    using OpenNFS.Server.Delegations;

    /// <summary>
    /// A delegation granted by one instance, recorded so other instances can see it.
    /// </summary>
    /// <remarks>
    /// Delegations stay per instance: only the granting instance can recall one. The store records them so a
    /// conflicting open on another instance is refused with <see cref="NfsStateConflictKind.Delegation"/>, and so a
    /// store can refuse a delegation when another instance holds conflicting state. Instances are immutable.
    /// </remarks>
    public sealed class NfsStateDelegation
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateDelegation"/> class.
        /// </summary>
        /// <param name="delegationKey">Unique key of this delegation.</param>
        /// <param name="fileKey">File the delegation covers.</param>
        /// <param name="clientKey">Key of the client holding the delegation.</param>
        /// <param name="instanceId">Identifier of the granting instance.</param>
        /// <param name="kind">Delegation kind; must be <see cref="NfsDelegationKind.Read"/> or <see cref="NfsDelegationKind.Write"/>.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is empty or <paramref name="kind"/> is <see cref="NfsDelegationKind.None"/>.</exception>
        public NfsStateDelegation(string delegationKey, string fileKey, string clientKey, string instanceId, NfsDelegationKind kind)
        {
            if (kind != NfsDelegationKind.Read && kind != NfsDelegationKind.Write)
            {
                throw new ArgumentException("A recorded delegation must be a read or write delegation.", nameof(kind));
            }

            DelegationKey = NfsStateGuard.RequireText(delegationKey, nameof(delegationKey));
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            ClientKey = NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            Kind = kind;
        }

        /// <summary>
        /// Gets the unique key of this delegation.
        /// </summary>
        public string DelegationKey { get; }

        /// <summary>
        /// Gets the file key.
        /// </summary>
        public string FileKey { get; }

        /// <summary>
        /// Gets the key of the client holding the delegation.
        /// </summary>
        public string ClientKey { get; }

        /// <summary>
        /// Gets the identifier of the granting instance.
        /// </summary>
        public string InstanceId { get; }

        /// <summary>
        /// Gets the delegation kind.
        /// </summary>
        public NfsDelegationKind Kind { get; }

        /// <summary>
        /// Returns true when an open with the given access and deny bits by another client conflicts with this
        /// delegation (RFC 7530 section 10.4: a read delegation conflicts with write access or a read deny; a write
        /// delegation conflicts with any open).
        /// </summary>
        /// <param name="shareAccess">The requested share access bits.</param>
        /// <param name="shareDeny">The requested share deny bits.</param>
        /// <returns>True when the open conflicts with the delegation.</returns>
        public bool ConflictsWithOpen(uint shareAccess, uint shareDeny)
        {
            return Kind == NfsDelegationKind.Write
                || (shareAccess & 2U) != 0U
                || (shareDeny & 1U) != 0U;
        }
    }
}
