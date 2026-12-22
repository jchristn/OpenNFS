namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// How a SEQUENCE operation was classified against its slot (RFC 8881 Section 2.10.6.1).
    /// </summary>
    internal enum Nfs41SequenceDisposition
    {
        Error = 0,

        New = 1,

        ReplayCached = 2,

        ReplayUncached = 3,
    }
}
