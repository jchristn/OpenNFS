namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;

    internal sealed class NfsStateFileKeyComparer : IEqualityComparer<string>
    {
        internal static readonly NfsStateFileKeyComparer Instance = new NfsStateFileKeyComparer();

        public bool Equals(string? x, string? y)
        {
            return NfsStateFileKeys.AreSame(x, y);
        }

        public int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            return NfsStateFileKeys.IsIdentityKey(obj)
                ? StringComparer.Ordinal.GetHashCode(obj)
                : StringComparer.OrdinalIgnoreCase.GetHashCode(obj);
        }
    }
}
