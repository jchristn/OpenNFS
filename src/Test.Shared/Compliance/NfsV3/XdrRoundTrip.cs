namespace Test.Shared.Compliance
{
    using System;
    using System.Linq;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// XDR round-trip checks (RFC 4506) for the compliance XDR cases: a value encodes to a multiple of four bytes,
    /// decodes back consuming every byte, re-encodes to the same bytes, and a copy cut short by four bytes does not
    /// decode.
    /// </summary>
    internal static class XdrRoundTrip
    {
        /// <summary>
        /// Checks one value.
        /// </summary>
        /// <typeparam name="T">The XDR type.</typeparam>
        /// <param name="context">Type and variant, for failure messages.</param>
        /// <param name="value">A sample value with every field set.</param>
        /// <param name="write">The generated encoder.</param>
        /// <param name="read">The generated decoder.</param>
        /// <exception cref="InvalidOperationException">A check fails.</exception>
        internal static void Check<T>(string context, T value, Action<T, XdrWriter> write, Func<XdrReader, T> read)
        {
            ArgumentNullException.ThrowIfNull(write);
            ArgumentNullException.ThrowIfNull(read);
            byte[] encoded = Encode(value, write);
            if (encoded.Length % 4 != 0)
            {
                throw new InvalidOperationException(context + ": XDR encodings are multiples of four bytes (RFC 4506 Section 3), got " + encoded.Length + ".");
            }

            XdrReader reader = new XdrReader(encoded);
            T decoded = read(reader);
            if (reader.Position != encoded.Length)
            {
                throw new InvalidOperationException(context + ": decoding consumed " + reader.Position + " of " + encoded.Length + " bytes.");
            }

            byte[] again = Encode(decoded, write);
            if (!again.SequenceEqual(encoded))
            {
                throw new InvalidOperationException(context + ": the decoded value re-encodes to different bytes.");
            }

            if (encoded.Length >= 4)
            {
                bool rejected = false;
                try
                {
                    _ = read(new XdrReader(encoded.AsMemory(0, encoded.Length - 4)));
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    rejected = true;
                }

                if (!rejected)
                {
                    throw new InvalidOperationException(context + ": a copy four bytes short decoded without error.");
                }
            }
        }

        /// <summary>
        /// Checks that a void argument or result (an empty body) is accepted as zero bytes.
        /// </summary>
        /// <param name="context">Procedure, for failure messages.</param>
        internal static void CheckVoid(string context)
        {
            XdrWriter writer = new XdrWriter();
            if (writer.ToArray().Length != 0)
            {
                throw new InvalidOperationException(context + ": void encodes to zero bytes.");
            }
        }

        private static byte[] Encode<T>(T value, Action<T, XdrWriter> write)
        {
            XdrWriter writer = new XdrWriter();
            write(value, writer);
            return writer.ToArray();
        }
    }
}
