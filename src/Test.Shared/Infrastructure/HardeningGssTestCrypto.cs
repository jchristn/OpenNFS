namespace Test.Shared.Infrastructure
{
    using System;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>
    /// The deterministic stand-in for Kerberos V5 that the RPCSEC_GSS hardening tests share between the server-side test
    /// mechanism and the test client: a per-context key derived from the principal and the handle, an HMAC-SHA-256 MIC
    /// (GSS_GetMIC / GSS_VerifyMIC), and a keystream wrap that carries its own MIC (GSS_Wrap / GSS_Unwrap). Not secure; it
    /// only has to make a wrong key, a changed byte, or a wrong message detectable.
    /// </summary>
    internal static class HardeningGssTestCrypto
    {
        internal const int MicLength = 16;

        internal static byte[] DeriveKey(string principal, ReadOnlySpan<byte> handle)
        {
            byte[] material = Encoding.UTF8.GetBytes("opennfs-gss-test|" + principal + "|" + Convert.ToHexString(handle));
            return SHA256.HashData(material);
        }

        internal static byte[] Mic(byte[] key, ReadOnlySpan<byte> message)
        {
            byte[] full = HMACSHA256.HashData(key, message);
            return full.AsSpan(0, MicLength).ToArray();
        }

        internal static bool VerifyMic(byte[] key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> checksum)
        {
            return checksum.Length == MicLength && CryptographicOperations.FixedTimeEquals(Mic(key, message), checksum);
        }

        internal static byte[] Wrap(byte[] key, ReadOnlySpan<byte> plaintext)
        {
            byte[] output = new byte[MicLength + plaintext.Length];
            Mic(key, plaintext).CopyTo(output, 0);
            byte[] stream = KeyStream(key, plaintext.Length);
            for (int index = 0; index < plaintext.Length; index++)
            {
                output[MicLength + index] = (byte)(plaintext[index] ^ stream[index]);
            }

            return output;
        }

        internal static byte[] Unwrap(byte[] key, ReadOnlySpan<byte> wrapped)
        {
            if (wrapped.Length < MicLength)
            {
                throw new CryptographicException("The wrapped token is shorter than its checksum.");
            }

            int length = wrapped.Length - MicLength;
            byte[] stream = KeyStream(key, length);
            byte[] plaintext = new byte[length];
            for (int index = 0; index < length; index++)
            {
                plaintext[index] = (byte)(wrapped[MicLength + index] ^ stream[index]);
            }

            if (!VerifyMic(key, plaintext, wrapped.Slice(0, MicLength)))
            {
                throw new CryptographicException("The wrapped token does not verify.");
            }

            return plaintext;
        }

        private static byte[] KeyStream(byte[] key, int length)
        {
            byte[] stream = new byte[length];
            byte[] counter = new byte[4];
            int offset = 0;
            uint block = 0U;
            while (offset < length)
            {
                counter[0] = (byte)(block >> 24);
                counter[1] = (byte)(block >> 16);
                counter[2] = (byte)(block >> 8);
                counter[3] = (byte)block;
                byte[] chunk = HMACSHA256.HashData(key, counter);
                int take = Math.Min(chunk.Length, length - offset);
                Array.Copy(chunk, 0, stream, offset, take);
                offset += take;
                block++;
            }

            return stream;
        }
    }
}
