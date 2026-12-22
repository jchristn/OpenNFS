namespace OpenNFS.Server.Internal.V42
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.State;

    /// <summary>
    /// RFC 8881 section 8.4.2, which NFSv4.2 inherits (RFC 7862 section 1: NFSv4.2 extends NFSv4.1 and keeps its rules): during a grace period an operation that
    /// reads or writes file data is refused with NFS4ERR_GRACE unless no state that may still be reclaimed could conflict
    /// with it. The NFSv4.2 server holds no open or lock state of its own, so it never has reclaimable records of its
    /// own clients; the state store answers from the reclaim records of the other protocols and instances.
    /// </summary>
    internal static class Nfs42GraceIoSupport
    {
        internal static async Task<bool> ConflictsAsync(
            OpenNfsServer server,
            Nfs42ResolvedHandle handle,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(handle);

            string fileKey = server.Settings.UsesOpaqueIdentity
                ? NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(handle.Target, handle.PathInfo))
                : NfsStateFileKeys.Create(handle.Target.ExportPath, handle.Target.SourcePath);
            return await server.Settings.State.ResolvedStore.HasReclaimableConflictAsync(
                fileKey,
                null,
                kind,
                offset,
                length,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
