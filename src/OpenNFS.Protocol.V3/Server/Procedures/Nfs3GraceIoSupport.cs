namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.State;

    /// <summary>
    /// Holds NFSv3 READ, WRITE, and SETATTR of size off a file while a grace period is active and a lock or share
    /// reservation that a client may still reclaim could conflict with them. NFSv3 has no grace error; the request is
    /// answered with NFS3ERR_JUKEBOX, which tells the client to retry later (RFC 1813 section 2.6).
    /// </summary>
    internal static class Nfs3GraceIoSupport
    {
        internal static async Task<bool> ShouldDeferAsync(
            OpenNfsServer server,
            NfsFileHandleTarget target,
            NfsPathInfo pathInfo,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(pathInfo);

            string fileKey = server.Settings.UsesOpaqueIdentity
                ? NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(target, pathInfo))
                : NfsStateFileKeys.Create(target.ExportPath, target.SourcePath);
            string? machineName = NfsCallerContextScope.Current?.AuthSys?.MachineName;
            string? requesterIdentity = string.IsNullOrWhiteSpace(machineName)
                ? null
                : NfsStateClientIdentities.CreateNlm(machineName);
            return await server.Settings.State.ResolvedStore.HasReclaimableConflictAsync(
                fileKey,
                requesterIdentity,
                kind,
                offset,
                length,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
