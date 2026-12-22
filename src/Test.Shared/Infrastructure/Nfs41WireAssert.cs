namespace Test.Shared.Infrastructure
{
    using System;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Assertions over NFSv4.1 COMPOUND replies for the server wire tests.
    /// </summary>
    internal static class Nfs41WireAssert
    {
        internal static void Compound(COMPOUND4res result, nfsstat4 expected, string label)
        {
            ArgumentNullException.ThrowIfNull(result);
            if (result.status != expected)
            {
                throw new InvalidOperationException(
                    label + ": expected COMPOUND status " + expected + " but got " + result.status + " " + Describe(result) + ".");
            }
        }

        internal static void Status(COMPOUND4res result, int index, nfsstat4 expected, string label)
        {
            ArgumentNullException.ThrowIfNull(result);
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            if (index >= results.Length)
            {
                throw new InvalidOperationException(
                    label + ": expected operation " + index + " to return " + expected + " but the reply has only " + results.Length + " results " + Describe(result) + ".");
            }

            nfsstat4 actual = Nfs41WireTestClient.StatusOf(results[index]);
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    label + ": expected operation " + index + " (" + results[index].resop + ") to return " + expected + " but got " + actual + " " + Describe(result) + ".");
            }
        }

        internal static void Final(COMPOUND4res result, nfsstat4 expected, string label)
        {
            ArgumentNullException.ThrowIfNull(result);
            int count = result.resarray?.Length ?? 0;
            Compound(result, expected, label);
            Status(result, count - 1, expected, label);
        }

        internal static void ResultCount(COMPOUND4res result, int expected, string label)
        {
            int count = result.resarray?.Length ?? 0;
            if (count != expected)
            {
                throw new InvalidOperationException(label + ": expected " + expected + " results but got " + count + " " + Describe(result) + ".");
            }
        }

        internal static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static string Describe(COMPOUND4res result)
        {
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            string[] parts = new string[results.Length];
            for (int index = 0; index < results.Length; index++)
            {
                parts[index] = results[index].resop + "=" + Nfs41WireTestClient.StatusOf(results[index]);
            }

            return "[" + string.Join(", ", parts) + "]";
        }
    }
}
