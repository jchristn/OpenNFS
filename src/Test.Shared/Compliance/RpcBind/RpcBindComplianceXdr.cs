namespace Test.Shared.Compliance
{
    using System;
    using System.Linq;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// XDR round-trip checks for the port mapper and rpcbind argument and result types (RFC 1833, RFC 4506).
    /// </summary>
    internal static class RpcBindComplianceXdr
    {
        /// <summary>
        /// Encodes a value, checks the bytes against the expected RFC 4506 encoding when one is given, decodes them,
        /// requires the whole buffer to be consumed, and requires the decoded value to encode to the same bytes.
        /// </summary>
        internal static T RoundTrip<T>(string subject, T value, Action<XdrWriter, T> write, Func<XdrReader, T> read, byte[]? expected = null)
        {
            byte[] encoded = RpcBindComplianceHarness.Encode(value, write);
            if (expected is not null && !encoded.SequenceEqual(expected))
            {
                throw new InvalidOperationException(subject + " encoded as " + Convert.ToHexString(encoded) + ", expected " + Convert.ToHexString(expected) + ".");
            }

            if (encoded.Length % 4 != 0)
            {
                throw new InvalidOperationException(subject + " encoded to " + encoded.Length + " bytes, not a multiple of four.");
            }

            XdrReader reader = new XdrReader(encoded);
            T decoded = read(reader);
            reader.EnsureFullyConsumed();
            byte[] again = RpcBindComplianceHarness.Encode(decoded, write);
            if (!again.SequenceEqual(encoded))
            {
                throw new InvalidOperationException(subject + " did not survive a decode and encode: " + Convert.ToHexString(again) + " versus " + Convert.ToHexString(encoded) + ".");
            }

            return decoded;
        }

        internal static void RequireRejected<T>(string subject, byte[] encoded, Func<XdrReader, T> read)
        {
            try
            {
                XdrReader reader = new XdrReader(encoded);
                read(reader);
                reader.EnsureFullyConsumed();
            }
            catch (XdrDataException)
            {
                return;
            }

            throw new InvalidOperationException(subject + " decoded from malformed bytes " + Convert.ToHexString(encoded) + ".");
        }

        internal static byte[] Words(params uint[] words)
        {
            byte[] bytes = new byte[words.Length * 4];
            for (int index = 0; index < words.Length; index++)
            {
                bytes[index * 4] = (byte)(words[index] >> 24);
                bytes[(index * 4) + 1] = (byte)(words[index] >> 16);
                bytes[(index * 4) + 2] = (byte)(words[index] >> 8);
                bytes[(index * 4) + 3] = (byte)words[index];
            }

            return bytes;
        }
    }
}
