namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Byte-level mutations for the decode-hardening fuzz suites: truncation, trailing garbage, flipped bytes, hostile length
    /// and count words, and inserted or removed words. Every mutation is drawn from the caller's seeded random stream.
    /// </summary>
    internal static class HardeningDecodeMutator
    {
        private static readonly uint[] HostileWords = new uint[]
        {
            0U,
            1U,
            2U,
            3U,
            0x7FU,
            0x80U,
            0x81U,
            0x100U,
            0x401U,
            0x1001U,
            0xFFFFU,
            0x10000U,
            0x7FFFFFFFU,
            0x80000000U,
            0xFFFFFFFEU,
            0xFFFFFFFFU,
        };

        /// <summary>
        /// Returns a mutated copy of <paramref name="input"/>; bytes before <paramref name="protectedPrefix"/> are kept unless the
        /// payload is truncated into them. The returned description names each mutation applied, for failure messages.
        /// </summary>
        internal static byte[] Mutate(byte[] input, Random random, int protectedPrefix, StringBuilder description)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(random);
            ArgumentNullException.ThrowIfNull(description);
            List<byte> bytes = new List<byte>(input);
            int prefix = Math.Min(protectedPrefix, bytes.Count);
            int mutations = random.Next(4);
            if (mutations == 0)
            {
                description.Append("none");
            }

            for (int index = 0; index < mutations; index++)
            {
                int kind = random.Next(8);
                int span = bytes.Count - prefix;
                switch (kind)
                {
                    case 0:
                        {
                            int keep = span <= 0 ? prefix : prefix + random.Next(span);
                            if (random.Next(2) == 0)
                            {
                                keep &= ~3;
                            }

                            keep = Math.Max(0, Math.Min(keep, bytes.Count));
                            bytes.RemoveRange(keep, bytes.Count - keep);
                            Append(description, "truncate@" + keep);
                            break;
                        }

                    case 1:
                        {
                            int extra = 1 + random.Next(16);
                            for (int added = 0; added < extra; added++)
                            {
                                bytes.Add((byte)random.Next(256));
                            }

                            Append(description, "append" + extra);
                            break;
                        }

                    case 2:
                        {
                            if (span <= 0)
                            {
                                break;
                            }

                            int position = prefix + random.Next(span);
                            byte flip = (byte)(1 << random.Next(8));
                            bytes[position] ^= flip;
                            Append(description, "flip@" + position);
                            break;
                        }

                    case 3:
                    case 4:
                    case 5:
                        {
                            int words = span / 4;
                            if (words <= 0)
                            {
                                break;
                            }

                            int position = prefix + (random.Next(words) * 4);
                            uint word = random.Next(3) == 0
                                ? unchecked((uint)random.Next(int.MinValue, int.MaxValue))
                                : HostileWords[random.Next(HostileWords.Length)];
                            byte[] encoded = new byte[4];
                            BinaryPrimitives.WriteUInt32BigEndian(encoded, word);
                            for (int offset = 0; offset < 4 && position + offset < bytes.Count; offset++)
                            {
                                bytes[position + offset] = encoded[offset];
                            }

                            Append(description, "word@" + position + "=0x" + word.ToString("X", CultureInfo.InvariantCulture));
                            break;
                        }

                    case 6:
                        {
                            int words = span / 4;
                            int position = prefix + (words <= 0 ? 0 : random.Next(words + 1) * 4);
                            position = Math.Min(position, bytes.Count);
                            byte[] inserted = new byte[4];
                            BinaryPrimitives.WriteUInt32BigEndian(inserted, HostileWords[random.Next(HostileWords.Length)]);
                            bytes.InsertRange(position, inserted);
                            Append(description, "insert@" + position);
                            break;
                        }

                    default:
                        {
                            int words = span / 4;
                            if (words <= 0)
                            {
                                break;
                            }

                            int position = prefix + (random.Next(words) * 4);
                            bytes.RemoveRange(position, Math.Min(4, bytes.Count - position));
                            Append(description, "delete@" + position);
                            break;
                        }
                }
            }

            return bytes.ToArray();
        }

        internal static string Hex(ReadOnlySpan<byte> bytes, int maximum)
        {
            StringBuilder builder = new StringBuilder();
            int count = Math.Min(bytes.Length, maximum);
            for (int index = 0; index < count; index++)
            {
                builder.Append(bytes[index].ToString("x2", CultureInfo.InvariantCulture));
            }

            if (bytes.Length > maximum)
            {
                builder.Append("...(" + bytes.Length + " bytes)");
            }

            return builder.ToString();
        }

        private static void Append(StringBuilder description, string text)
        {
            if (description.Length > 0)
            {
                description.Append(',');
            }

            description.Append(text);
        }
    }
}
