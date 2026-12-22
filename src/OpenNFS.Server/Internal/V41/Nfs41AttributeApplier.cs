namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Applies a decoded <see cref="Nfs41SetAttributeUpdate"/> to the host, recording which attributes were set
    /// so SETATTR can report attrsset even on partial failure (RFC 8881 18.30.3).
    /// </summary>
    internal static class Nfs41AttributeApplier
    {
        internal static async Task<Nfs41AttributeApplyResult> ApplyAsync(
            Nfs41HostGateway host,
            Nfs41ResolvedHandle handle,
            Nfs41SetAttributeUpdate update,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(handle);
            ArgumentNullException.ThrowIfNull(update);
            List<int> set = new List<int>();
            string path = handle.Target.SourcePath;
            NfsPathKind kind = handle.PathInfo.Kind;
            try
            {
                if (update.HasIdentityUpdate)
                {
                    await host.SetIdentityAsync(path, kind, update.Owner, update.OwnerGroup, cancellationToken).ConfigureAwait(false);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_OWNER);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_OWNER_GROUP);
                }

                if (update.HasAclUpdate)
                {
                    await host.SetAclAsync(path, kind, update.AclEntries!, cancellationToken).ConfigureAwait(false);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_ACL);
                }

                if (update.HasAttributeMutation)
                {
                    await host.SetAttributesAsync(
                        path,
                        kind,
                        update.Size,
                        update.Mode,
                        update.AccessTimeUtc,
                        update.ModificationTimeUtc,
                        cancellationToken).ConfigureAwait(false);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_SIZE);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_MODE);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_TIME_ACCESS_SET);
                    AddIfRequested(update, set, (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET);
                }
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return new Nfs41AttributeApplyResult(Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE), set);
            }

            set.Sort();
            return new Nfs41AttributeApplyResult(nfsstat4.NFS4_OK, set);
        }

        private static void AddIfRequested(Nfs41SetAttributeUpdate update, List<int> set, int attributeId)
        {
            for (int index = 0; index < update.AttributeIds.Count; index++)
            {
                if (update.AttributeIds[index] == attributeId)
                {
                    set.Add(attributeId);
                    return;
                }
            }
        }
    }
}
