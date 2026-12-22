namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Assertions over NFSv4.0 COMPOUND replies for the compliance cases (RFC 7530 15.2: the reply holds the results up to
    /// and including the first failing operation, and its status is that operation's status).
    /// </summary>
    internal static class Nfs40Check
    {
        internal static void That(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static void Ok(COMPOUND4res result, string what)
        {
            if (result.status != nfsstat4.NFS4_OK)
            {
                throw new InvalidOperationException(what + " failed with " + result.status + Describe(result) + ".");
            }
        }

        internal static nfs_resop4 Last(COMPOUND4res result)
        {
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            That(results.Length > 0, "The COMPOUND reply has no results.");
            return results[results.Length - 1];
        }

        internal static nfs_resop4 Find(COMPOUND4res result, nfs_opnum4 operation)
        {
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            for (int index = results.Length - 1; index >= 0; index--)
            {
                if (results[index].resop == operation)
                {
                    return results[index];
                }
            }

            throw new InvalidOperationException("The COMPOUND reply has no " + operation + " result" + Describe(result) + ".");
        }

        /// <summary>
        /// Checks that the COMPOUND failed at its last result with <paramref name="expected"/>, that the result is for
        /// <paramref name="operation"/>, and that the COMPOUND status equals it.
        /// </summary>
        internal static nfs_resop4 Fails(COMPOUND4res result, nfs_opnum4 operation, nfsstat4 expected, string what)
        {
            nfs_resop4 last = Last(result);
            nfsstat4 status = Nfs40Ops.StatusOf(last);
            if (last.resop != operation || status != expected || result.status != expected)
            {
                throw new InvalidOperationException(
                    what + ": expected " + operation + " to fail with " + expected + ", got " + last.resop + " " + status
                    + " (COMPOUND status " + result.status + ")" + Describe(result) + ".");
            }

            return last;
        }

        internal static string Describe(COMPOUND4res result)
        {
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            string text = " [";
            for (int index = 0; index < results.Length; index++)
            {
                text += (index == 0 ? string.Empty : ", ") + results[index].resop + "=" + Nfs40Ops.StatusOf(results[index]);
            }

            return text + "]";
        }
    }
}
