namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// The kind of locking state a non-special stateid designates (RFC 8881 Section 8.2.1).
    /// </summary>
    internal enum Nfs41StateKind
    {
        Open = 0,

        Lock = 1,

        Delegation = 2,
    }
}
