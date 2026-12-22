namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// A directory entry paired with its READDIR cookie.
    /// </summary>
    internal sealed class Nfs41DirectoryCandidate
    {
        internal Nfs41DirectoryCandidate(ulong cookie, NfsDirectoryEntryInfo entry)
        {
            Cookie = cookie;
            Entry = entry;
        }

        internal ulong Cookie { get; }

        internal NfsDirectoryEntryInfo Entry { get; }
    }
}
