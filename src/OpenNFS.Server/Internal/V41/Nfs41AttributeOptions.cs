namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// Server-wide values reported through NFSv4.1 file attributes.
    /// </summary>
    internal sealed class Nfs41AttributeOptions
    {
        internal Nfs41AttributeOptions(uint leaseTimeSeconds, uint maximumReadSize, uint maximumWriteSize, bool persistentHandles = true)
        {
            LeaseTimeSeconds = leaseTimeSeconds;
            MaximumReadSize = maximumReadSize;
            MaximumWriteSize = maximumWriteSize;
            PersistentHandles = persistentHandles;
        }

        internal uint LeaseTimeSeconds { get; }

        internal uint MaximumReadSize { get; }

        internal uint MaximumWriteSize { get; }

        internal bool PersistentHandles { get; }
    }
}
