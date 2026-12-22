namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// Per-RPC facts the COMPOUND executor needs: the connection, the caller's principal and credential.
    /// </summary>
    internal sealed class Nfs41RequestContext
    {
        internal Nfs41RequestContext(string connectionId, string principal, uint authFlavor, uint? uid, uint? gid, int requestSize)
        {
            ArgumentException.ThrowIfNullOrEmpty(connectionId);
            ArgumentNullException.ThrowIfNull(principal);
            ConnectionId = connectionId;
            Principal = principal;
            AuthFlavor = authFlavor;
            Uid = uid;
            Gid = gid;
            RequestSize = requestSize;
        }

        internal string ConnectionId { get; }

        /// <summary>A stable principal string such as "sys:0" or "none", compared for client ID ownership (RFC 8881 2.4).</summary>
        internal string Principal { get; }

        internal uint AuthFlavor { get; }

        internal uint? Uid { get; }

        internal uint? Gid { get; }

        internal int RequestSize { get; }
    }
}
