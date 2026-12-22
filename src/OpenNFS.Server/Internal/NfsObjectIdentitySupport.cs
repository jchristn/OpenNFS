namespace OpenNFS.Server.Internal
{
    using System;

    /// <summary>
    /// Helpers shared by the protocol paths for hosts whose source identifiers are opaque (<c>INfsObjectIdentity</c>).
    /// </summary>
    internal static class NfsObjectIdentitySupport
    {
        /// <summary>
        /// Identity scheme used when an opaque host supplies no <see cref="NfsPathInfo.Identity"/>: the source identifier
        /// itself is the stable identity.
        /// </summary>
        internal const string SourceIdentifierScheme = "source";

        /// <summary>
        /// Returns <paramref name="target"/> carrying the stable identity reported in <paramref name="pathInfo"/> when the
        /// target has none, so every filehandle minted for an object encodes the same identity.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="pathInfo">Path information for the same object, or null.</param>
        /// <returns>The target, or a copy with the identity attached.</returns>
        internal static NfsFileHandleTarget WithIdentity(NfsFileHandleTarget target, NfsPathInfo? pathInfo)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (target.StableIdentity is not null || pathInfo?.Identity is null)
            {
                return target;
            }

            return new NfsFileHandleTarget(target.ExportPath, target.SourcePath, pathInfo.Identity);
        }

        /// <summary>
        /// Resolves the stable identity of an object: the host-reported identity, then the identity encoded in the
        /// filehandle target, then the source identifier itself.
        /// </summary>
        /// <param name="target">The object's target.</param>
        /// <param name="pathInfo">Fresh path information for the object, or null.</param>
        /// <returns>The identity.</returns>
        internal static NfsFileHandleIdentity ResolveIdentity(NfsFileHandleTarget target, NfsPathInfo? pathInfo)
        {
            ArgumentNullException.ThrowIfNull(target);
            return pathInfo?.Identity
                ?? target.StableIdentity
                ?? new NfsFileHandleIdentity(SourceIdentifierScheme, target.SourcePath);
        }

        /// <summary>
        /// Builds the key NFSv4 open, lock, and delegation state is stored under for an opaque-identity object. The key does
        /// not include the export path, so state conflicts across exports that reach the same object.
        /// </summary>
        /// <param name="identity">The object's stable identity.</param>
        /// <returns>The state key.</returns>
        internal static string BuildStateKey(NfsFileHandleIdentity identity)
        {
            ArgumentNullException.ThrowIfNull(identity);
            return "id|" + identity.Scheme.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + identity.Scheme + "|" + identity.Value;
        }

        /// <summary>
        /// Compares two opaque source identifiers. Opaque identifiers are compared only for ordinal equality.
        /// </summary>
        /// <param name="left">The first identifier.</param>
        /// <param name="right">The second identifier.</param>
        /// <returns>True when they name the same object.</returns>
        internal static bool IsSameObject(string left, string right)
        {
            return string.Equals(left, right, StringComparison.Ordinal);
        }
    }
}
