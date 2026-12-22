namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// A resolved handle, or the status explaining why resolution failed.
    /// </summary>
    internal sealed class Nfs41HandleResolution
    {
        private Nfs41HandleResolution(Nfs41ResolvedHandle? handle, nfsstat4 status)
        {
            Handle = handle;
            Status = status;
        }

        internal Nfs41ResolvedHandle? Handle { get; }

        internal nfsstat4 Status { get; }

        internal static Nfs41HandleResolution Success(Nfs41ResolvedHandle handle)
        {
            return new Nfs41HandleResolution(handle, nfsstat4.NFS4_OK);
        }

        internal static Nfs41HandleResolution Failure(nfsstat4 status)
        {
            return new Nfs41HandleResolution(null, status);
        }
    }
}
