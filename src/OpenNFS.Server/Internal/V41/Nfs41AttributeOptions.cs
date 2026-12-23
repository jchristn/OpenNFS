namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// Server-wide values reported through NFSv4.1 file attributes.
    /// </summary>
    internal sealed class Nfs41AttributeOptions
    {
        internal Nfs41AttributeOptions(uint leaseTimeSeconds, uint maximumReadSize, uint maximumWriteSize, bool persistentHandles = true)
            : this(leaseTimeSeconds, maximumReadSize, maximumWriteSize, persistentHandles, 1U)
        {
        }

        internal Nfs41AttributeOptions(uint leaseTimeSeconds, uint maximumReadSize, uint maximumWriteSize, bool persistentHandles, uint minorVersion)
        {
            LeaseTimeSeconds = leaseTimeSeconds;
            MaximumReadSize = maximumReadSize;
            MaximumWriteSize = maximumWriteSize;
            PersistentHandles = persistentHandles;
            MinorVersion = minorVersion;
        }

        internal uint LeaseTimeSeconds { get; }

        internal uint MaximumReadSize { get; }

        internal uint MaximumWriteSize { get; }

        internal bool PersistentHandles { get; }

        /// <summary>
        /// The NFSv4 minor version of the COMPOUND the attributes are encoded for: 1, or 2 for the attributes RFC 7862
        /// Section 12.2 adds. Decides what supported_attrs reports.
        /// </summary>
        internal uint MinorVersion { get; }

        internal Nfs41AttributeOptions WithMinorVersion(uint minorVersion)
        {
            return minorVersion == MinorVersion
                ? this
                : new Nfs41AttributeOptions(LeaseTimeSeconds, MaximumReadSize, MaximumWriteSize, PersistentHandles, minorVersion);
        }
    }
}
