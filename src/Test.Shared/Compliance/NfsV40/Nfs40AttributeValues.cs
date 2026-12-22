namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes the attribute values of an fattr4 (RFC 7530 Section 5) for the attributes the compliance cases request:
    /// numbers map to <see cref="ulong"/>, booleans to <see cref="bool"/>, opaques and strings to <see cref="byte"/> arrays,
    /// fsid to a two-element <see cref="ulong"/> array and bitmaps to <see cref="uint"/> arrays.
    /// </summary>
    internal sealed class Nfs40AttributeValues
    {
        private readonly Dictionary<int, object> _Values = new Dictionary<int, object>();

        private Nfs40AttributeValues()
        {
        }

        /// <summary>Gets the attribute numbers present in the bitmap, in order.</summary>
        internal List<int> Present { get; } = new List<int>();

        internal static Nfs40AttributeValues Decode(fattr4 attributes)
        {
            ArgumentNullException.ThrowIfNull(attributes);
            Nfs40AttributeValues decoded = new Nfs40AttributeValues();
            uint[] mask = attributes.attrmask?.Value ?? Array.Empty<uint>();
            XdrReader reader = new XdrReader(attributes.attr_vals?.Value ?? Array.Empty<byte>());
            for (int word = 0; word < mask.Length; word++)
            {
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((mask[word] & (1U << bit)) == 0U)
                    {
                        continue;
                    }

                    int number = (word * 32) + bit;
                    decoded.Present.Add(number);
                    decoded._Values[number] = ReadValue(reader, number);
                }
            }

            reader.EnsureFullyConsumed();
            return decoded;
        }

        internal bool Has(int number)
        {
            return _Values.ContainsKey(number);
        }

        internal ulong Number(int number)
        {
            return (ulong)_Values[number];
        }

        internal bool Flag(int number)
        {
            return (bool)_Values[number];
        }

        internal byte[] Opaque(int number)
        {
            return (byte[])_Values[number];
        }

        internal ulong[] Pair(int number)
        {
            return (ulong[])_Values[number];
        }

        internal uint[] Bits(int number)
        {
            return (uint[])_Values[number];
        }

        private static object ReadValue(XdrReader reader, int number)
        {
            switch (number)
            {
                case 0:
                    {
                        uint count = reader.ReadUInt32();
                        uint[] words = new uint[count];
                        for (int index = 0; index < count; index++)
                        {
                            words[index] = reader.ReadUInt32();
                        }

                        return words;
                    }

                case 1:
                case 2:
                case 10:
                case 11:
                case 13:
                case 28:
                case 29:
                case 33:
                case 35:
                    return (ulong)reader.ReadUInt32();
                case 3:
                case 4:
                case 20:
                case 21:
                case 22:
                case 23:
                case 27:
                case 30:
                case 31:
                case 38:
                case 39:
                case 40:
                case 42:
                case 43:
                case 44:
                case 45:
                case 55:
                    return reader.ReadUInt64();
                case 5:
                case 6:
                case 7:
                case 9:
                case 14:
                case 15:
                case 16:
                case 17:
                case 18:
                case 25:
                case 26:
                case 34:
                case 46:
                    return reader.ReadBoolean();
                case 8:
                    return new[] { reader.ReadUInt64(), reader.ReadUInt64() };
                case 19:
                case 32:
                case 36:
                case 37:
                    return reader.ReadVariableOpaque();
                case 41:
                    return new[] { (ulong)reader.ReadUInt32(), (ulong)reader.ReadUInt32() };
                case 47:
                case 49:
                case 50:
                case 51:
                case 52:
                case 53:
                    return new[] { (ulong)reader.ReadInt64(), (ulong)reader.ReadUInt32() };
                default:
                    throw new InvalidOperationException("The compliance attribute decoder does not know attribute " + number + "; request only known attributes.");
            }
        }
    }
}
