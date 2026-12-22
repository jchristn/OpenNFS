namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// What an OPEN claim names: the parent directory and component (CLAIM_NULL), and the existing file if any.
    /// </summary>
    internal sealed class Nfs41OpenTarget
    {
        internal Nfs41OpenTarget(nfsstat4 status, Nfs41ResolvedHandle? directory, string? name, Nfs41ResolvedHandle? existing)
        {
            Status = status;
            Directory = directory;
            Name = name;
            Existing = existing;
        }

        internal nfsstat4 Status { get; }

        internal Nfs41ResolvedHandle? Directory { get; }

        internal string? Name { get; }

        internal Nfs41ResolvedHandle? Existing { get; }

        internal static Nfs41OpenTarget Failure(nfsstat4 status)
        {
            return new Nfs41OpenTarget(status, null, null, null);
        }
    }
}
