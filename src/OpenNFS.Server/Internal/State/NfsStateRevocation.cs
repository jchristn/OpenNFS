namespace OpenNFS.Server.Internal.State
{
    /// <summary>
    /// Names the state to revoke by its keys in the state store: one open, the locks of one owner on one file, or all of one
    /// client.
    /// </summary>
    internal sealed class NfsStateRevocation
    {
        private NfsStateRevocation(string? openKey, string? clientKey, string? ownerKey, string? fileKey)
        {
            OpenKey = openKey;
            ClientKey = clientKey;
            OwnerKey = ownerKey;
            FileKey = fileKey;
        }

        internal string? OpenKey { get; }

        internal string? ClientKey { get; }

        internal string? OwnerKey { get; }

        internal string? FileKey { get; }

        internal static NfsStateRevocation Open(string openKey) => new NfsStateRevocation(openKey, null, null, null);

        internal static NfsStateRevocation Locks(string clientKey, string ownerKey, string fileKey) => new NfsStateRevocation(null, clientKey, ownerKey, fileKey);

        internal static NfsStateRevocation Client(string clientKey) => new NfsStateRevocation(null, clientKey, null, null);
    }
}
