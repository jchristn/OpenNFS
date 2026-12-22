namespace OpenNFS.Server.State
{
    using System;

    internal static class NfsStateGuard
    {
        internal static string RequireText(string? value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("The state-store field '" + parameterName + "' must contain a non-empty value.", parameterName);
            }

            return value;
        }

        internal static uint RequireShareAccess(uint shareAccess, string parameterName)
        {
            if (shareAccess < 1U || shareAccess > 3U)
            {
                throw new ArgumentOutOfRangeException(parameterName, shareAccess, "The share access must be 1 (read), 2 (write), or 3 (both).");
            }

            return shareAccess;
        }

        internal static uint RequireShareDeny(uint shareDeny, string parameterName)
        {
            if (shareDeny > 3U)
            {
                throw new ArgumentOutOfRangeException(parameterName, shareDeny, "The share deny must be between 0 (none) and 3 (both).");
            }

            return shareDeny;
        }
    }
}
