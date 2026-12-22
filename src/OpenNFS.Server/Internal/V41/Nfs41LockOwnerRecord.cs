namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// A lock-owner of a client ID.
    /// </summary>
    internal sealed class Nfs41LockOwnerRecord
    {
        internal Nfs41LockOwnerRecord(Nfs41ClientRecord client, byte[] owner)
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
