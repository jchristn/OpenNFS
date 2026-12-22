namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// An open-owner of a client ID. NFSv4.1 does not use open-owner seqids (RFC 8881 Section 8.8).
    /// </summary>
    internal sealed class Nfs41OpenOwnerRecord
    {
        internal Nfs41OpenOwnerRecord(Nfs41ClientRecord client, byte[] owner)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(owner);
            Client = client;
            Owner = owner;
            Key = Convert.ToHexString(owner);
        }

        internal Nfs41ClientRecord Client { get; }

        internal byte[] Owner { get; }

        internal string Key { get; }
    }
}
