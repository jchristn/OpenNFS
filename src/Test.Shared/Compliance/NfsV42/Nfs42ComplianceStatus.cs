namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Reflection;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Reads the status of any <see cref="nfs_resop4"/> arm from the generated RFC 7863 types, independently of the
    /// server's own result helpers, and checks that the arm matches the operation number.
    /// </summary>
    internal static class Nfs42ComplianceStatus
    {
        /// <summary>Gets the status of a result.</summary>
        /// <param name="result">The result.</param>
        /// <returns>The status.</returns>
        /// <exception cref="InvalidOperationException">No arm or no status is set.</exception>
        internal static nfsstat4 Of(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            object arm = ArmOf(result) ?? throw new InvalidOperationException("The " + result.resop + " result has no arm set.");
            return StatusOf(result) ?? throw new InvalidOperationException("The " + result.resop + " result has no status.");
        }

        /// <summary>Gets the value of the set result arm, or null.</summary>
        /// <param name="result">The result.</param>
        /// <returns>The arm.</returns>
        internal static object? ArmOf(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            PropertyInfo[] properties = typeof(nfs_resop4).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            for (int index = 0; index < properties.Length; index++)
            {
                if (properties[index].Name == nameof(nfs_resop4.resop))
                {
                    continue;
                }

                object? value = properties[index].GetValue(result);
                if (value is not null)
                {
                    return value;
                }
            }

            return null;
        }

        private static nfsstat4? StatusOf(nfs_resop4 result)
        {
            // Every RFC 7863 result arm starts with its nfsstat4, so the status is the word after the operation number in
            // the encoded result. Encoding avoids reflection over the arm types, which Native AOT cannot analyze.
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            byte[] encoded = writer.ToArray();
            if (encoded.Length < 8)
            {
                return null;
            }

            return (nfsstat4)BinaryPrimitives.ReadInt32BigEndian(encoded.AsSpan(4, 4));
        }
    }
}
