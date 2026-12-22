namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Encodes RFC 7863 COMPOUND results for byte comparison.
    /// </summary>
    internal static class Nfs42ComplianceCodec
    {
        /// <summary>Encodes a COMPOUND4res.</summary>
        /// <param name="result">The result.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] Encode(COMPOUND4res result)
        {
            ArgumentNullException.ThrowIfNull(result);
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            return writer.ToArray();
        }
    }
}
