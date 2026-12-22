namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Assertions and builders shared by the NFSv4.1 operation compliance cases: names with raw bytes, attribute
    /// values decoded from a GETATTR reply, change_info4 and stateid checks. Thread safe (stateless).
    /// </summary>
    internal static class NfsV41ComplianceChecks
    {
        /// <summary>NFS4_FHSIZE (RFC 8881 Section 3.2).</summary>
        internal const int MaximumHandleSize = 128;

        /// <summary>A component with the given raw bytes.</summary>
        /// <param name="bytes">Name bytes.</param>
        /// <returns>The component.</returns>
        internal static component4 RawComponent(byte[] bytes)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = bytes } } };
        }

        /// <summary>LOOKUP of a name given as raw bytes.</summary>
        /// <param name="bytes">Name bytes.</param>
        /// <returns>The operation.</returns>
        internal static nfs_argop4 LookupRaw(byte[] bytes)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = RawComponent(bytes) } };
        }

        /// <summary>A name of the given length.</summary>
        /// <param name="length">Length.</param>
        /// <returns>The name.</returns>
        internal static string LongName(int length)
        {
            return new string('n', length);
        }

        /// <summary>Decodes fixed-size attribute values of a GETATTR reply (type, change, size, fileid, mode, numlinks).</summary>
        /// <param name="attributes">Reply attributes.</param>
        /// <returns>Attribute number to value.</returns>
        internal static Dictionary<uint, ulong> Decode(fattr4 attributes)
        {
            Dictionary<uint, ulong> values = new Dictionary<uint, ulong>();
            uint[] mask = attributes.attrmask?.Value ?? Array.Empty<uint>();
            byte[] data = attributes.attr_vals?.Value ?? Array.Empty<byte>();
            int position = 0;
            for (uint attribute = 0; attribute < mask.Length * 32U; attribute++)
            {
                if ((mask[attribute / 32U] & (1U << (int)(attribute % 32U))) == 0U)
                {
                    continue;
                }

                int size = FixedSize(attribute);
                if (size == 0)
                {
                    throw new InvalidOperationException("Attribute " + attribute + " has no fixed size known to the compliance checks.");
                }

                values[attribute] = size == 4
                    ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position, 4))
                    : BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(position, 8));
                position += size;
            }

            Nfs41WireAssert.True(position == data.Length, "attr_vals must hold exactly the attributes of attrmask " + string.Join(",", mask) + " (" + position + " bytes decoded, " + data.Length + " present).");
            return values;
        }

        private static int FixedSize(uint attribute)
        {
            switch (attribute)
            {
                case 1U:
                case 33U:
                case 35U:
                    return 4;
                case 3U:
                case 4U:
                case 20U:
                    return 8;
                default:
                    return 0;
            }
        }

        /// <summary>Asserts change_info4 shows a change of a directory.</summary>
        /// <param name="info">Change info.</param>
        /// <param name="label">Label.</param>
        internal static void Changed(change_info4? info, string label)
        {
            Nfs41WireAssert.True(info?.before is not null && info.after is not null, label + ": change_info4 must carry before and after.");
            Nfs41WireAssert.True(info!.after!.Value != info.before!.Value, label + ": the directory change attribute must differ before and after (RFC 8881 3.3.3).");
        }

        /// <summary>Asserts a stateid has the next seqid and the same other field.</summary>
        /// <param name="next">New stateid.</param>
        /// <param name="previous">Previous stateid.</param>
        /// <param name="label">Label.</param>
        internal static void Advanced(stateid4? next, stateid4 previous, string label)
        {
            Nfs41WireAssert.True(next?.other is { Length: 12 }, label + ": stateid other is 12 bytes.");
            Nfs41WireAssert.True(next!.other!.AsSpan().SequenceEqual(previous.other), label + ": the stateid other field must not change (RFC 8881 8.2.2).");
            Nfs41WireAssert.True(next.seqid == previous.seqid + 1U, label + ": seqid must advance by one (8.2.2), was " + previous.seqid + " now " + next.seqid + ".");
        }

        /// <summary>A stateid no server issued.</summary>
        /// <returns>The stateid.</returns>
        internal static stateid4 Bogus()
        {
            return Nfs41WireOps.StateId(1U, Encoding.ASCII.GetBytes("bogusstateid"));
        }

        /// <summary>Gets the decoded name of a directory entry.</summary>
        /// <param name="entry">Entry.</param>
        /// <returns>The name.</returns>
        internal static string Name(entry4 entry)
        {
            return Encoding.UTF8.GetString(entry.name!.Value!.Value!.Value!);
        }
    }
}
