namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Turns wire filehandles, export roots, children and parents into <see cref="Nfs41ResolvedHandle"/> values.
    /// </summary>
    internal sealed class Nfs41HandleResolver
    {
        /// <summary>RFC 8881 Section 4.2.1: NFS4_FHSIZE.</summary>
        internal const int MaximumFileHandleSize = 128;

        private readonly Nfs41HostGateway _Host;

        internal Nfs41HandleResolver(Nfs41HostGateway host)
        {
            ArgumentNullException.ThrowIfNull(host);
            _Host = host;
        }

        internal async Task<Nfs41HandleResolution> ResolveRootAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> exports = await _Host.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            if (exports.Count == 0)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            OpenNfsExportDefinition root = SelectRootExport(exports);
            Nfs41ResolvedHandle handle = await CreateAsync(root, new NfsFileHandleTarget(root.ExportPath, root.SourcePath), cancellationToken).ConfigureAwait(false);
            return Nfs41HandleResolution.Success(handle);
        }

        internal async Task<Nfs41HandleResolution> ResolveWireHandleAsync(nfs_fh4? handle, CancellationToken cancellationToken)
        {
            byte[]? bytes = handle?.Value;
            if (bytes is null)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_BADXDR);
            }

            if (bytes.Length == 0 || bytes.Length > MaximumFileHandleSize)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_BADHANDLE);
            }

            NfsFileHandleResolution resolution;
            try
            {
                resolution = await _Host.ResolveFileHandleAsync(bytes, cancellationToken).ConfigureAwait(false);
            }
            catch (ArgumentException)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_BADHANDLE);
            }

            if (resolution.IsMalformed && !resolution.Found)
            {
                // RFC 8881 15.1.2.1: bytes that fail the server's handle format checks are NFS4ERR_BADHANDLE.
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_BADHANDLE);
            }

            if (!resolution.Found || resolution.Target is null)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            OpenNfsExportDefinition? export = await FindExportAsync(resolution.Target.ExportPath, cancellationToken).ConfigureAwait(false);
            if (export is null)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            NfsPathInfo pathInfo = await _Host.GetPathInfoAsync(resolution.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            if (!pathInfo.Exists)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            return Nfs41HandleResolution.Success(new Nfs41ResolvedHandle(export, new NfsFileHandle(bytes), resolution.Target, pathInfo, _Host.HasObjectIdentity));
        }

        /// <summary>
        /// Re-reads the path information of a handle; a target that no longer exists is NFS4ERR_STALE.
        /// </summary>
        internal async Task<Nfs41HandleResolution> RefreshAsync(Nfs41ResolvedHandle handle, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(handle);
            NfsPathInfo pathInfo;
            try
            {
                pathInfo = await _Host.GetPathInfoAsync(handle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }
            catch (DirectoryNotFoundException)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            if (!pathInfo.Exists)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            return Nfs41HandleResolution.Success(handle.WithPathInfo(pathInfo));
        }

        internal async Task<Nfs41HandleResolution> LookupChildAsync(Nfs41ResolvedHandle directory, string name, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(directory);
            NfsPathInfo pathInfo;
            try
            {
                pathInfo = await _Host.LookupPathAsync(directory.Target.SourcePath, name, cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }
            catch (DirectoryNotFoundException)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            if (!pathInfo.Exists)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            Nfs41ResolvedHandle child = await CreateWithInfoAsync(
                directory.Export,
                new NfsFileHandleTarget(directory.Target.ExportPath, pathInfo.Path),
                pathInfo,
                cancellationToken).ConfigureAwait(false);
            return Nfs41HandleResolution.Success(child);
        }

        internal async Task<Nfs41HandleResolution> ResolveParentAsync(Nfs41ResolvedHandle handle, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(handle);
            OpenNfsExportDefinition export = handle.Export;
            if (_Host.HasObjectIdentity)
            {
                return await ResolveOpaqueParentAsync(handle, cancellationToken).ConfigureAwait(false);
            }

            if (IsSamePath(handle.Target.SourcePath, export.SourcePath))
            {
                // RFC 8881 18.14.3: LOOKUPP at the root of the server namespace is NFS4ERR_NOENT.
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            string? parent = NfsSourcePath.GetDirectoryName(handle.Target.SourcePath);
            if (string.IsNullOrEmpty(parent) || !(IsSamePath(parent, export.SourcePath) || IsDescendantPath(parent, export.SourcePath)))
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            Nfs41ResolvedHandle resolved = await CreateAsync(export, new NfsFileHandleTarget(handle.Target.ExportPath, parent), cancellationToken).ConfigureAwait(false);
            if (!resolved.PathInfo.Exists)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            return Nfs41HandleResolution.Success(resolved);
        }

        internal async Task<Nfs41ResolvedHandle> CreateAsync(OpenNfsExportDefinition export, NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            NfsPathInfo pathInfo = await _Host.GetPathInfoAsync(target.SourcePath, cancellationToken).ConfigureAwait(false);
            return await CreateWithInfoAsync(export, target, pathInfo, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<Nfs41ResolvedHandle> CreateWithInfoAsync(
            OpenNfsExportDefinition export,
            NfsFileHandleTarget target,
            NfsPathInfo pathInfo,
            CancellationToken cancellationToken)
        {
            NfsFileHandleTarget identifiedTarget = NfsObjectIdentitySupport.WithIdentity(target, pathInfo);
            NfsFileHandle fileHandle = await _Host.CreateFileHandleAsync(identifiedTarget, cancellationToken).ConfigureAwait(false);
            return new Nfs41ResolvedHandle(export, fileHandle, identifiedTarget, pathInfo, _Host.HasObjectIdentity);
        }

        /// <summary>
        /// Reports whether two handles name the same object: ordinal equality of opaque identifiers, otherwise of
        /// normalized paths.
        /// </summary>
        internal bool IsSameObject(Nfs41ResolvedHandle left, Nfs41ResolvedHandle right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            return _Host.HasObjectIdentity
                ? NfsObjectIdentitySupport.IsSameObject(left.Target.SourcePath, right.Target.SourcePath)
                : IsSamePath(left.Target.SourcePath, right.Target.SourcePath);
        }

        /// <summary>
        /// Reports whether a directory is the given ancestor or lies beneath it (the RENAME "into itself" check);
        /// opaque hosts are walked upward with GetParentAsync.
        /// </summary>
        internal async Task<bool> IsSameOrBeneathAsync(Nfs41ResolvedHandle directory, Nfs41ResolvedHandle ancestor, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(directory);
            ArgumentNullException.ThrowIfNull(ancestor);
            if (!_Host.HasObjectIdentity)
            {
                return IsSamePath(directory.Target.SourcePath, ancestor.Target.SourcePath)
                    || IsDescendantPath(directory.Target.SourcePath, ancestor.Target.SourcePath);
            }

            return await _Host.IsSameOrBeneathAsync(directory.Export, directory.Target.SourcePath, ancestor.Target.SourcePath, cancellationToken).ConfigureAwait(false);
        }

        private async Task<Nfs41HandleResolution> ResolveOpaqueParentAsync(Nfs41ResolvedHandle handle, CancellationToken cancellationToken)
        {
            OpenNfsExportDefinition export = handle.Export;
            if (NfsObjectIdentitySupport.IsSameObject(handle.Target.SourcePath, export.SourcePath))
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            // The object must still be inside the export before the server walks above it.
            bool member = await _Host.CheckExportMembershipAsync(export, handle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            if (!member)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_STALE);
            }

            NfsPathInfo? parent = await _Host.GetParentAsync(export, handle.Target.SourcePath, cancellationToken).ConfigureAwait(false);
            if (parent is null || !parent.Exists)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOENT);
            }

            Nfs41ResolvedHandle resolved = await CreateWithInfoAsync(
                export,
                new NfsFileHandleTarget(handle.Target.ExportPath, parent.Path),
                parent,
                cancellationToken).ConfigureAwait(false);
            return Nfs41HandleResolution.Success(resolved);
        }

        internal static bool IsSamePath(string left, string right)
        {
            return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.Ordinal);
        }

        internal static bool IsDescendantPath(string candidate, string parent)
        {
            string normalizedCandidate = NormalizePath(candidate);
            string normalizedParent = NormalizePath(parent);
            if (normalizedCandidate.Length <= normalizedParent.Length
                || !normalizedCandidate.StartsWith(normalizedParent, StringComparison.Ordinal))
            {
                return false;
            }

            return NfsSourcePath.IsSeparator(normalizedCandidate[normalizedParent.Length])
                || (normalizedParent.Length > 0 && NfsSourcePath.IsSeparator(normalizedParent[normalizedParent.Length - 1]));
        }

        private static string NormalizePath(string path)
        {
            string trimmed = path;
            while (trimmed.Length > 1 && NfsSourcePath.IsSeparator(trimmed[trimmed.Length - 1]))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }

            return trimmed;
        }

        private static OpenNfsExportDefinition SelectRootExport(IReadOnlyList<OpenNfsExportDefinition> exports)
        {
            OpenNfsExportDefinition selected = exports[0];
            for (int index = 0; index < exports.Count; index++)
            {
                OpenNfsExportDefinition candidate = exports[index];
                if (string.Equals(candidate.ExportPath, "/", StringComparison.Ordinal))
                {
                    return candidate;
                }

                if (string.CompareOrdinal(candidate.ExportPath, selected.ExportPath) < 0)
                {
                    selected = candidate;
                }
            }

            return selected;
        }

        private async Task<OpenNfsExportDefinition?> FindExportAsync(string exportPath, CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> exports = await _Host.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < exports.Count; index++)
            {
                if (string.Equals(exports[index].ExportPath, exportPath, StringComparison.Ordinal))
                {
                    return exports[index];
                }
            }

            return null;
        }
    }
}
