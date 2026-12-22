namespace OpenNFS.Server.Internal
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Canonical real paths of host-local paths: every symbolic link and <c>..</c> resolved, and on case-insensitive
    /// file systems the case of each component as stored. Used to keep the handles of a host-local file system inside
    /// its exports.
    /// </summary>
    internal static class NfsHostRealPath
    {
        private const int MaximumLinkHops = 40;

        /// <summary>
        /// Gets the comparison for canonical real paths: ordinal on Linux and macOS, where <c>realpath(3)</c> returns
        /// the stored case, and ordinal ignoring case on Windows, where the managed resolution keeps the given case.
        /// </summary>
        internal static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        /// <summary>
        /// Returns the canonical real path of an existing path, or null when it does not exist or cannot be resolved.
        /// </summary>
        internal static string? TryResolve(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0)
            {
                return null;
            }

            return OperatingSystem.IsWindows() ? TryResolveManaged(path) : TryResolveUnix(path);
        }

        /// <summary>
        /// Reports whether <paramref name="candidate"/> is <paramref name="root"/> or lies beneath it; both are canonical
        /// real paths. A sibling that shares a prefix (<c>/export2</c> for <c>/export</c>) is not beneath it.
        /// </summary>
        internal static bool IsSameOrBeneath(string candidate, string root)
        {
            string trimmedRoot = TrimTrailingSeparators(root);
            string trimmedCandidate = TrimTrailingSeparators(candidate);
            if (string.Equals(trimmedCandidate, trimmedRoot, Comparison))
            {
                return true;
            }

            if (trimmedRoot.Length > 0 && IsSeparator(trimmedRoot[trimmedRoot.Length - 1]))
            {
                // The file system root ("/" or "C:\").
                return trimmedCandidate.StartsWith(trimmedRoot, Comparison);
            }

            return trimmedCandidate.Length > trimmedRoot.Length
                && trimmedCandidate.StartsWith(trimmedRoot, Comparison)
                && IsSeparator(trimmedCandidate[trimmedRoot.Length]);
        }

        private static string? TryResolveUnix(string path)
        {
            IntPtr resolved = IntPtr.Zero;
            try
            {
                resolved = realpath(path, IntPtr.Zero);
                return resolved == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(resolved);
            }
            catch (DllNotFoundException)
            {
                return TryResolveManaged(path);
            }
            catch (EntryPointNotFoundException)
            {
                return TryResolveManaged(path);
            }
            finally
            {
                if (resolved != IntPtr.Zero)
                {
                    free(resolved);
                }
            }
        }

        private static string? TryResolveManaged(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string? root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root))
                {
                    return null;
                }

                string current = root;
                string remaining = full.Substring(root.Length);
                int hops = 0;
                while (remaining.Length > 0)
                {
                    int separator = remaining.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
                    string component = separator < 0 ? remaining : remaining.Substring(0, separator);
                    remaining = separator < 0 ? string.Empty : remaining.Substring(separator + 1);
                    if (component.Length == 0 || component == ".")
                    {
                        continue;
                    }

                    if (component == "..")
                    {
                        current = Path.GetDirectoryName(current) ?? current;
                        continue;
                    }

                    string next = Path.Combine(current, component);
                    FileSystemInfo info = new FileInfo(next);
                    if (!info.Exists)
                    {
                        info = new DirectoryInfo(next);
                        if (!info.Exists)
                        {
                            return null;
                        }
                    }

                    string? linkTarget = info.LinkTarget;
                    if (linkTarget is null)
                    {
                        current = next;
                        continue;
                    }

                    if (++hops > MaximumLinkHops)
                    {
                        return null;
                    }

                    string targetPath = Path.IsPathRooted(linkTarget) ? linkTarget : Path.Combine(current, linkTarget);
                    string fullTarget = Path.GetFullPath(targetPath);
                    string? targetRoot = Path.GetPathRoot(fullTarget);
                    if (string.IsNullOrEmpty(targetRoot))
                    {
                        return null;
                    }

                    current = targetRoot;
                    string rest = fullTarget.Substring(targetRoot.Length);
                    remaining = remaining.Length == 0 ? rest : Path.Combine(rest, remaining);
                }

                return current;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        private static string TrimTrailingSeparators(string path)
        {
            string trimmed = path;
            while (trimmed.Length > 1 && IsSeparator(trimmed[trimmed.Length - 1]) && !IsVolumeRoot(trimmed))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }

            return trimmed;
        }

        private static bool IsVolumeRoot(string path)
        {
            return OperatingSystem.IsWindows() && path.Length == 3 && path[1] == ':';
        }

        private static bool IsSeparator(char value)
        {
            return value == '/' || (OperatingSystem.IsWindows() && value == '\\');
        }

        [DllImport("libc", EntryPoint = "realpath", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr realpath(string path, IntPtr resolvedPath);

        [DllImport("libc", EntryPoint = "free")]
        private static extern void free(IntPtr pointer);
    }
}
