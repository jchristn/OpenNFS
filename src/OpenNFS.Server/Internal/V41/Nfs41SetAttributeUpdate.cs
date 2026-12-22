namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The settable attributes decoded from an NFSv4.1 fattr4 (SETATTR, CREATE, OPEN createattrs, EXCLUSIVE4_1 cva_attrs).
    /// </summary>
    internal sealed class Nfs41SetAttributeUpdate
    {
        internal Nfs41SetAttributeUpdate(
            ulong? size,
            uint? mode,
            DateTimeOffset? accessTimeUtc,
            DateTimeOffset? modificationTimeUtc,
            string? owner,
            string? ownerGroup,
            IReadOnlyList<NfsAclEntry>? aclEntries,
            IReadOnlyList<int> attributeIds)
        {
            ArgumentNullException.ThrowIfNull(attributeIds);
            Size = size;
            Mode = mode;
            AccessTimeUtc = accessTimeUtc;
            ModificationTimeUtc = modificationTimeUtc;
            Owner = owner;
            OwnerGroup = ownerGroup;
            AclEntries = aclEntries;
            AttributeIds = attributeIds;
        }

        internal ulong? Size { get; }

        internal uint? Mode { get; }

        internal DateTimeOffset? AccessTimeUtc { get; }

        internal DateTimeOffset? ModificationTimeUtc { get; }

        internal string? Owner { get; }

        internal string? OwnerGroup { get; }

        internal IReadOnlyList<NfsAclEntry>? AclEntries { get; }

        internal bool HasAttributeMutation => Size.HasValue || Mode.HasValue || AccessTimeUtc.HasValue || ModificationTimeUtc.HasValue;

        internal bool HasIdentityUpdate => Owner is not null || OwnerGroup is not null;

        internal bool HasAclUpdate => AclEntries is not null;

        internal bool IsEmpty => AttributeIds.Count == 0;

        /// <summary>
        /// Gets the attribute ids present in the request, ascending.
        /// </summary>
        internal IReadOnlyList<int> AttributeIds { get; }
    }
}
