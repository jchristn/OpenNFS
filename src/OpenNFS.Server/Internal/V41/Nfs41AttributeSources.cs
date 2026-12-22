namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Host-provided values needed to encode one object's attributes: identity, ACL, and space figures.
    /// </summary>
    internal sealed class Nfs41AttributeSources
    {
        internal Nfs41AttributeSources(NfsGetIdentityResponse? identity, NfsGetAclResponse? acl, Nfs41SpaceInfo space)
        {
            ArgumentNullException.ThrowIfNull(space);
            Identity = identity;
            Acl = acl;
            Space = space;
        }

        internal NfsGetIdentityResponse? Identity { get; }

        internal NfsGetAclResponse? Acl { get; }

        internal Nfs41SpaceInfo Space { get; }
    }
}
