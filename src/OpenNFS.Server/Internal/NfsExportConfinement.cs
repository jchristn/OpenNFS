namespace OpenNFS.Server.Internal
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Keeps every resolved filehandle inside a configured export, whatever provider issued it: a target whose source
    /// path lies outside the source path of every configured export (the export the handle names is tried first) is
    /// treated as not found, so every protocol answers it as stale (RFC 1813 section 2.6 NFS3ERR_STALE, RFC 7530 section 13.1.2.7 and
    /// RFC 8881 section 15.1.2.7 NFS4ERR_STALE: "access to it has been revoked").
    /// </summary>
    /// <remarks>
    /// Opaque source identifiers of an <c>INfsObjectIdentity</c> host are checked with the host's
    /// <c>CheckExportMembershipAsync</c>. Other source paths are compared component by component (a sibling such as
    /// <c>/export2</c> is not inside <c>/export</c>), and a source path with a <c>.</c> or <c>..</c> component is never
    /// inside an export. For <see cref="LocalNfsFileSystem"/> the comparison uses canonical real paths: the export root
    /// and the parent directory of the target are resolved on the host (symbolic links, <c>..</c>, and the stored case on
    /// case-insensitive file systems), so a handle reached through a symbolic link that leaves the export is outside it.
    /// The target's own last component is not followed: a handle may name a symbolic link inside the export whose
    /// target lies outside it (READLINK returns the link text). Files the server retained after a removal while they
    /// were open are inside. This type is thread safe.
    /// </remarks>
    internal sealed class NfsExportConfinement
    {
        private readonly OpenNfsServerSettings _Settings;

        internal NfsExportConfinement(OpenNfsServerSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _Settings = settings;
        }

        internal async Task<bool> IsConfinedAsync(NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            cancellationToken.ThrowIfCancellationRequested();

            // A file kept after its removal while open (by this instance, or by another instance over the same local file
            // system), and an opaque object this server holds open, may name no directory entry, so it may be in no export;
            // its handles were issued inside one.
            if ((_Settings.RemovedFiles is not null && _Settings.RemovedFiles.IsRetainedPath(target.SourcePath))
                || (_Settings.FileSystem is LocalNfsFileSystem local && local.IsRetainedPath(target.SourcePath))
                || (_Settings.TrackedObjectIdentity is not null && _Settings.TrackedObjectIdentity.IsRetained(target.SourcePath)))
            {
                return true;
            }

            IReadOnlyList<OpenNfsExportDefinition> exports = await GetExportsAsync(cancellationToken).ConfigureAwait(false);

            // The export the handle names is checked first; a target inside any other configured export is inside too.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int index = 0; index < exports.Count; index++)
                {
                    OpenNfsExportDefinition export = exports[index];
                    bool named = string.Equals(export.ExportPath, target.ExportPath, StringComparison.Ordinal);
                    if (named != (pass == 0))
                    {
                        continue;
                    }

                    if (await IsInsideAsync(target, export, cancellationToken).ConfigureAwait(false))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private async Task<bool> IsInsideAsync(NfsFileHandleTarget target, OpenNfsExportDefinition export, CancellationToken cancellationToken)
        {
            if (_Settings.InstrumentedObjectIdentity is not null)
            {
                NfsCheckExportMembershipResponse? membership = await _Settings.InstrumentedObjectIdentity.CheckExportMembershipAsync(
                    new NfsCheckExportMembershipRequest(export.ExportPath, export.SourcePath, target.SourcePath, cancellationToken)).ConfigureAwait(false);
                return membership is not null && membership.IsMember;
            }

            if (!IsLexicallyInside(target.SourcePath, export.SourcePath))
            {
                return false;
            }

            if (_Settings.FileSystem is LocalNfsFileSystem)
            {
                return IsRealPathInside(target.SourcePath, export.SourcePath);
            }

            return true;
        }

        /// <summary>
        /// Reports whether <paramref name="sourcePath"/> is <paramref name="rootSourcePath"/> or beneath it, compared
        /// component by component with both <c>/</c> and <c>\</c> as separators. A <c>.</c> or <c>..</c> component in the
        /// source path is never inside; in the root it is resolved.
        /// </summary>
        internal static bool IsLexicallyInside(string sourcePath, string rootSourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(rootSourcePath) || sourcePath.IndexOf('\0') >= 0)
            {
                return false;
            }

            if (NfsSourcePath.IsSeparator(sourcePath[0]) != NfsSourcePath.IsSeparator(rootSourcePath[0]))
            {
                return false;
            }

            List<string>? root = Split(rootSourcePath, resolveDots: true);
            List<string>? candidate = Split(sourcePath, resolveDots: false);
            if (root is null || candidate is null || candidate.Count < root.Count)
            {
                return false;
            }

            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int index = 0; index < root.Count; index++)
            {
                if (!string.Equals(root[index], candidate[index], comparison))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsRealPathInside(string sourcePath, string rootSourcePath)
        {
            string? realRoot = NfsHostRealPath.TryResolve(rootSourcePath);
            if (realRoot is null)
            {
                return false;
            }

            List<string>? root = Split(rootSourcePath, resolveDots: true);
            List<string>? candidate = Split(sourcePath, resolveDots: false);
            if (root is not null && candidate is not null && root.Count == candidate.Count)
            {
                // The export root itself (IsLexicallyInside already matched every component).
                return true;
            }

            string? parent = NfsSourcePath.GetDirectoryName(sourcePath);
            string name = NfsSourcePath.GetFileName(sourcePath);
            if (parent is null || name.Length == 0)
            {
                return false;
            }

            string? realParent = NfsHostRealPath.TryResolve(parent);
            if (realParent is null)
            {
                return false;
            }

            // The last component is not followed, so a symbolic link inside the export is inside even when it points out.
            string realCandidate = realParent.EndsWith("/", StringComparison.Ordinal) || realParent.EndsWith("\\", StringComparison.Ordinal)
                ? realParent + name
                : realParent + System.IO.Path.DirectorySeparatorChar + name;
            return NfsHostRealPath.IsSameOrBeneath(realCandidate, realRoot);
        }

        private static List<string>? Split(string path, bool resolveDots)
        {
            List<string> components = new List<string>();
            int start = 0;
            for (int index = 0; index <= path.Length; index++)
            {
                if (index < path.Length && !NfsSourcePath.IsSeparator(path[index]))
                {
                    continue;
                }

                if (index > start)
                {
                    string component = path.Substring(start, index - start);
                    if (string.Equals(component, ".", StringComparison.Ordinal))
                    {
                        if (!resolveDots)
                        {
                            return null;
                        }
                    }
                    else if (string.Equals(component, "..", StringComparison.Ordinal))
                    {
                        if (!resolveDots)
                        {
                            return null;
                        }

                        if (components.Count > 0)
                        {
                            components.RemoveAt(components.Count - 1);
                        }
                    }
                    else
                    {
                        components.Add(component);
                    }
                }

                start = index + 1;
            }

            return components;
        }

        private async Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken)
        {
            NfsGetExportsResponse? response = await _Settings.ExportProvider.GetExportsAsync(new NfsGetExportsRequest(cancellationToken)).ConfigureAwait(false);
            if (response is null)
            {
                return Array.Empty<OpenNfsExportDefinition>();
            }

            List<OpenNfsExportDefinition> exports = new List<OpenNfsExportDefinition>(response.Exports.Count);
            foreach (OpenNfsExportDefinition? export in response.Exports)
            {
                if (export is not null)
                {
                    exports.Add(export);
                }
            }

            return exports;
        }
    }
}
