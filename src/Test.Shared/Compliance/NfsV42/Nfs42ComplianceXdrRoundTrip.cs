namespace Test.Shared.Compliance
{
    using System;
    using System.Collections;
    using System.Diagnostics.CodeAnalysis;
    using System.Reflection;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// XDR round trips over the generated RFC 7863 codecs. <see cref="Check"/> decodes bytes, requires that the decoder
    /// consumes exactly them and that encoding the value gives the same bytes. <see cref="Populated"/> decodes a value
    /// from a prefix followed by zeros (every array empty). The generated decoders are strict, so a zero that is not a
    /// member of an XDR enum or selects no arm of a union is rejected; each rejected word is replaced by the smallest
    /// value that the decoder accepts there (the first valid enum member or union arm), giving a valid initial value.
    /// It then changes each integer, boolean and opaque field to a non-default value, keeping a change only when the
    /// value still encodes; every kept change is checked with a full round trip, so the result exercises the codec on
    /// non-zero data.
    /// </summary>
    internal static class Nfs42ComplianceXdrRoundTrip
    {
        private const int ZeroPadding = 4096;

        private const int MaximumRepairs = 64;

        private const uint MaximumDiscriminant = 256U;

        /// <summary>Checks a round trip of encoded bytes.</summary>
        /// <typeparam name="T">Generated type.</typeparam>
        /// <param name="bytes">Encoded value.</param>
        /// <param name="read">Decoder.</param>
        /// <param name="write">Encoder.</param>
        /// <param name="what">Label.</param>
        /// <returns>The decoded value.</returns>
        /// <exception cref="InvalidOperationException">The round trip differs.</exception>
        internal static T Check<T>(byte[] bytes, Func<XdrReader, T> read, Action<T, XdrWriter> write, string what)
        {
            XdrReader reader = new XdrReader(bytes);
            T value = read(reader);
            Nfs42ComplianceAssert.Equal(bytes.Length, reader.Position, what + ": the decoder consumes exactly the encoded value (RFC 4506).");
            XdrWriter writer = new XdrWriter();
            write(value, writer);
            Nfs42ComplianceAssert.Bytes(bytes, writer.ToArray(), what + ": encoding the decoded value gives the same bytes (RFC 4506).");
            return value;
        }

        /// <summary>Builds a populated value and checks its round trip.</summary>
        /// <typeparam name="T">Generated type.</typeparam>
        /// <param name="prefix">Leading bytes (for example the operation number and status).</param>
        /// <param name="read">Decoder.</param>
        /// <param name="write">Encoder.</param>
        /// <param name="what">Label.</param>
        /// <returns>The encoded populated value.</returns>
        /// <exception cref="InvalidOperationException">A round trip differs.</exception>
        internal static byte[] Populated<T>(byte[] prefix, Func<XdrReader, T> read, Action<T, XdrWriter> write, string what)
            where T : class
        {
            byte[] buffer = new byte[prefix.Length + ZeroPadding];
            Buffer.BlockCopy(prefix, 0, buffer, 0, prefix.Length);
            RepairDiscriminants(buffer, prefix.Length, read, what);
            XdrReader reader = new XdrReader(buffer);
            T value = read(reader);
            byte[] initial = new byte[reader.Position];
            Buffer.BlockCopy(buffer, 0, initial, 0, initial.Length);
            Check(initial, read, write, what + " (initial value)");

            Mutate(value, value, read, write, what, 0);
            byte[] populated = Encode(value, write);
            Check(populated, read, write, what + " (populated value)");
            return populated;
        }

        /// <summary>
        /// Replaces, in place, every word after the prefix that the strict decoder rejects as an enum value or union
        /// discriminant with the smallest value it accepts there. An enum is rejected at the offset of its word, a union
        /// discriminant just after it, so both words are tried.
        /// </summary>
        private static void RepairDiscriminants<T>(byte[] buffer, int prefixLength, Func<XdrReader, T> read, string what)
        {
            for (int repair = 0; repair < MaximumRepairs; repair++)
            {
                int? failure = FailurePosition(buffer, read);
                if (failure is null)
                {
                    return;
                }

                if (!RepairAt(buffer, prefixLength, failure.Value, read))
                {
                    throw new InvalidOperationException(what + ": no value from 1 to " + MaximumDiscriminant + " is accepted by the decoder at offset " + failure.Value + ".");
                }
            }

            throw new InvalidOperationException(what + ": more than " + MaximumRepairs + " discriminants needed a valid value.");
        }

        private static bool RepairAt<T>(byte[] buffer, int prefixLength, int failure, Func<XdrReader, T> read)
        {
            int[] offsets = new int[] { failure, failure - 4 };
            for (int candidate = 0; candidate < offsets.Length; candidate++)
            {
                int offset = offsets[candidate];
                if (offset < prefixLength || offset % 4 != 0 || offset + 4 > buffer.Length)
                {
                    continue;
                }

                byte[] original = new byte[4];
                Buffer.BlockCopy(buffer, offset, original, 0, 4);
                for (uint value = 1U; value <= MaximumDiscriminant; value++)
                {
                    WriteWord(buffer, offset, value);
                    int? next = FailurePosition(buffer, read);
                    if (next is null || next.Value > failure)
                    {
                        return true;
                    }
                }

                Buffer.BlockCopy(original, 0, buffer, offset, 4);
            }

            return false;
        }

        private static int? FailurePosition<T>(byte[] buffer, Func<XdrReader, T> read)
        {
            try
            {
                _ = read(new XdrReader(buffer));
                return null;
            }
            catch (XdrDataException exception)
            {
                return exception.Position;
            }
        }

        private static void WriteWord(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static byte[] Encode<T>(T value, Action<T, XdrWriter> write)
        {
            XdrWriter writer = new XdrWriter();
            write(value, writer);
            return writer.ToArray();
        }

        private static bool Encodes<T>(T root, Action<T, XdrWriter> write)
        {
            try
            {
                _ = Encode(root, write);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2075",
            Justification = "Test-only population of generated XDR values: under Native AOT, properties whose metadata was trimmed are simply not mutated, and every value is still checked by the encode, decode, encode round trip.")]
        private static void Mutate<T>(object node, T root, Func<XdrReader, T> read, Action<T, XdrWriter> write, string what, int depth)
            where T : class
        {
            if (depth > 12)
            {
                return;
            }

            PropertyInfo[] properties = node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
            for (int index = 0; index < properties.Length; index++)
            {
                PropertyInfo property = properties[index];
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                object? current = property.GetValue(node);
                object? replacement = Replacement(property.PropertyType, current);
                if (replacement is not null)
                {
                    property.SetValue(node, replacement);
                    if (Encodes(root, write))
                    {
                        Check(Encode(root, write), read, write, what + " (" + node.GetType().Name + "." + property.Name + " changed)");
                    }
                    else
                    {
                        property.SetValue(node, current);
                    }

                    continue;
                }

                if (current is null || property.PropertyType.IsEnum || IsNullableEnum(property.PropertyType) || current is string)
                {
                    continue;
                }

                if (current is IList list && current is not byte[])
                {
                    for (int element = 0; element < list.Count; element++)
                    {
                        object? item = list[element];
                        if (item is not null && !item.GetType().IsPrimitive && !item.GetType().IsEnum)
                        {
                            Mutate(item, root, read, write, what, depth + 1);
                        }
                    }

                    continue;
                }

                if (!property.PropertyType.IsValueType)
                {
                    Mutate(current, root, read, write, what, depth + 1);
                }
            }
        }

        private static object? Replacement(Type type, object? current)
        {
            if (type == typeof(uint))
            {
                return 0x01020304U;
            }

            if (type == typeof(int))
            {
                return 0x01020304;
            }

            if (type == typeof(ulong))
            {
                return 0x0102030405060708UL;
            }

            if (type == typeof(long))
            {
                return 0x0102030405060708L;
            }

            if (type == typeof(bool))
            {
                return !(bool)(current ?? false);
            }

            if (type == typeof(byte[]) && current is byte[] bytes)
            {
                if (bytes.Length == 0)
                {
                    return new byte[] { 0x61, 0x62, 0x63 };
                }

                byte[] filled = new byte[bytes.Length];
                for (int index = 0; index < filled.Length; index++)
                {
                    filled[index] = (byte)(0xA0 + (index % 16));
                }

                return filled;
            }

            return null;
        }

        private static bool IsNullableEnum(Type type)
        {
            Type? underlying = Nullable.GetUnderlyingType(type);
            return underlying is not null && underlying.IsEnum;
        }
    }
}
