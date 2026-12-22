namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// Assertions for the NFSv4.2 compliance cases. Each failure names the RFC section that defines the expectation.
    /// </summary>
    internal static class Nfs42ComplianceAssert
    {
        /// <summary>Fails unless a condition holds.</summary>
        /// <param name="condition">Condition.</param>
        /// <param name="message">What the specification requires.</param>
        /// <exception cref="InvalidOperationException">The condition is false.</exception>
        internal static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>Fails unless two values are equal.</summary>
        /// <typeparam name="T">Value type.</typeparam>
        /// <param name="expected">Expected value.</param>
        /// <param name="actual">Actual value.</param>
        /// <param name="message">What the specification requires.</param>
        /// <exception cref="InvalidOperationException">The values differ.</exception>
        internal static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(message + " Expected " + expected + ", got " + actual + ".");
            }
        }

        /// <summary>Fails unless two byte sequences are equal.</summary>
        /// <param name="expected">Expected bytes.</param>
        /// <param name="actual">Actual bytes.</param>
        /// <param name="message">What the specification requires.</param>
        /// <exception cref="InvalidOperationException">The bytes differ.</exception>
        internal static void Bytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string message)
        {
            if (!expected.SequenceEqual(actual))
            {
                throw new InvalidOperationException(message + " Expected " + Convert.ToHexString(expected) + ", got " + Convert.ToHexString(actual) + ".");
            }
        }

        /// <summary>
        /// Checks a COMPOUND reply that stops at its last result: the COMPOUND status equals the last result's status
        /// (RFC 8881 16.2.3), the result count is <paramref name="count"/>, and the last result is the
        /// <paramref name="operation"/> arm with <paramref name="status"/>.
        /// </summary>
        /// <param name="result">The reply.</param>
        /// <param name="count">Expected number of results.</param>
        /// <param name="operation">Expected arm of the last result.</param>
        /// <param name="status">Expected status.</param>
        /// <param name="section">Section that defines the status.</param>
        /// <returns>The last result.</returns>
        /// <exception cref="InvalidOperationException">The reply differs.</exception>
        internal static nfs_resop4 Last(COMPOUND4res result, int count, nfs_opnum4 operation, nfsstat4 status, string section)
        {
            ArgumentNullException.ThrowIfNull(result);
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            string label = operation.ToString().Substring(3);
            Equal(count, results.Length, label + ": the COMPOUND must hold " + count + " results, ending at the first failure (RFC 8881 16.2.3).");
            nfs_resop4 last = results[results.Length - 1];
            Equal(operation, last.resop ?? nfs_opnum4.OP_ILLEGAL, label + ": the last result must be the " + label + " arm (RFC 8881 15.2, 16.2.3).");
            Equal(status, Nfs42ComplianceStatus.Of(last), label + ": wrong status (" + section + ").");
            Equal(status, result.status ?? nfsstat4.NFS4ERR_SERVERFAULT, label + ": the COMPOUND status must be the status of the last result (RFC 8881 16.2.3).");
            return last;
        }

        /// <summary>Checks that every result of a reply is NFS4_OK and returns the result list.</summary>
        /// <param name="result">The reply.</param>
        /// <param name="count">Expected count.</param>
        /// <param name="what">What was sent.</param>
        /// <returns>The results.</returns>
        /// <exception cref="InvalidOperationException">A result failed.</exception>
        internal static nfs_resop4[] AllOk(COMPOUND4res result, int count, string what)
        {
            ArgumentNullException.ThrowIfNull(result);
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            for (int index = 0; index < results.Length; index++)
            {
                nfsstat4 status = Nfs42ComplianceStatus.Of(results[index]);
                True(status == nfsstat4.NFS4_OK, what + ": result " + index + " (" + results[index].resop + ") failed with " + status + ".");
            }

            Equal(count, results.Length, what + ": result count.");
            Equal(nfsstat4.NFS4_OK, result.status ?? nfsstat4.NFS4ERR_SERVERFAULT, what + ": COMPOUND status.");
            return results;
        }
    }
}
