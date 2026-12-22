namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Text;

    /// <summary>
    /// One record of the durable filehandle log, with its binary encoding.
    /// </summary>
    internal sealed class DurableHandleRecord
    {
        private const int KindBytes = 1;
        private const int IdBytes = 8;
        private const int StringLengthBytes = 2;

        private DurableHandleRecord(
            DurableHandleRecordKind kind,
            ulong nodeId,
            ulong parentId,
            string separator,
            string name,
            ulong handleId,
            string exportPath,
            string identityScheme,
            string identityValue)
        {
            Kind = kind;
            NodeId = nodeId;
            ParentId = parentId;
            Separator = separator;
            Name = name;
            HandleId = handleId;
            ExportPath = exportPath;
            IdentityScheme = identityScheme;
            IdentityValue = identityValue;
        }

        internal DurableHandleRecordKind Kind { get; }

        internal ulong NodeId { get; }

        internal ulong ParentId { get; }

        internal string Separator { get; }

        internal string Name { get; }

        internal ulong HandleId { get; }

        internal string ExportPath { get; }

        internal string IdentityScheme { get; }

        internal string IdentityValue { get; }

        internal static DurableHandleRecord Node(ulong nodeId, ulong parentId, string separator, string name)
        {
            return new DurableHandleRecord(DurableHandleRecordKind.Node, nodeId, parentId, separator, name, 0UL, string.Empty, string.Empty, string.Empty);
        }

        internal static DurableHandleRecord NodeRemoved(ulong nodeId)
        {
            return new DurableHandleRecord(DurableHandleRecordKind.NodeRemoved, nodeId, 0UL, string.Empty, string.Empty, 0UL, string.Empty, string.Empty, string.Empty);
        }

        internal static DurableHandleRecord Handle(ulong handleId, ulong nodeId, string exportPath, string identityScheme, string identityValue)
        {
            return new DurableHandleRecord(DurableHandleRecordKind.Handle, nodeId, 0UL, string.Empty, string.Empty, handleId, exportPath, identityScheme, identityValue);
        }

        internal static DurableHandleRecord Counters(ulong nextNodeId, ulong nextHandleId)
        {
            return new DurableHandleRecord(DurableHandleRecordKind.Counters, nextNodeId, 0UL, string.Empty, string.Empty, nextHandleId, string.Empty, string.Empty, string.Empty);
        }

        internal static DurableHandleRecord Decode(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < KindBytes)
            {
                throw new InvalidDataException("A durable filehandle log record is empty.");
            }

            DurableHandleRecordKind kind = (DurableHandleRecordKind)payload[0];
            int position = KindBytes;
            switch (kind)
            {
                case DurableHandleRecordKind.Node:
                    {
                        ulong nodeId = ReadId(payload, ref position);
                        ulong parentId = ReadId(payload, ref position);
                        string separator = ReadString(payload, ref position);
                        string name = ReadString(payload, ref position);
                        return Node(nodeId, parentId, separator, name);
                    }

                case DurableHandleRecordKind.NodeRemoved:
                    return NodeRemoved(ReadId(payload, ref position));

                case DurableHandleRecordKind.Handle:
                    {
                        ulong handleId = ReadId(payload, ref position);
                        ulong nodeId = ReadId(payload, ref position);
                        string exportPath = ReadString(payload, ref position);
                        string scheme = ReadString(payload, ref position);
                        string value = ReadString(payload, ref position);
                        return Handle(handleId, nodeId, exportPath, scheme, value);
                    }

                case DurableHandleRecordKind.Counters:
                    {
                        ulong nextNodeId = ReadId(payload, ref position);
                        ulong nextHandleId = ReadId(payload, ref position);
                        return Counters(nextNodeId, nextHandleId);
                    }

                default:
                    throw new InvalidDataException("A durable filehandle log record has the unknown kind " + (byte)kind + ".");
            }
        }

        internal byte[] Encode()
        {
            byte[] separator = Encoding.UTF8.GetBytes(Separator);
            byte[] name = Encoding.UTF8.GetBytes(Name);
            byte[] exportPath = Encoding.UTF8.GetBytes(ExportPath);
            byte[] scheme = Encoding.UTF8.GetBytes(IdentityScheme);
            byte[] value = Encoding.UTF8.GetBytes(IdentityValue);
            int length = KindBytes + (IdBytes * 2) + (StringLengthBytes * 3) + separator.Length + name.Length + exportPath.Length + scheme.Length + value.Length;
            byte[] buffer = new byte[length];
            buffer[0] = (byte)Kind;
            int position = KindBytes;
            switch (Kind)
            {
                case DurableHandleRecordKind.Node:
                    WriteId(buffer, ref position, NodeId);
                    WriteId(buffer, ref position, ParentId);
                    WriteString(buffer, ref position, separator);
                    WriteString(buffer, ref position, name);
                    break;
                case DurableHandleRecordKind.NodeRemoved:
                    WriteId(buffer, ref position, NodeId);
                    break;
                case DurableHandleRecordKind.Handle:
                    WriteId(buffer, ref position, HandleId);
                    WriteId(buffer, ref position, NodeId);
                    WriteString(buffer, ref position, exportPath);
                    WriteString(buffer, ref position, scheme);
                    WriteString(buffer, ref position, value);
                    break;
                case DurableHandleRecordKind.Counters:
                    WriteId(buffer, ref position, NodeId);
                    WriteId(buffer, ref position, HandleId);
                    break;
                default:
                    throw new InvalidOperationException("Unknown durable filehandle record kind " + Kind + ".");
            }

            return buffer.AsSpan(0, position).ToArray();
        }

        private static ulong ReadId(ReadOnlySpan<byte> payload, ref int position)
        {
            if (payload.Length - position < IdBytes)
            {
                throw new InvalidDataException("A durable filehandle log record ends inside an id.");
            }

            ulong value = BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(position, IdBytes));
            position += IdBytes;
            return value;
        }

        private static string ReadString(ReadOnlySpan<byte> payload, ref int position)
        {
            if (payload.Length - position < StringLengthBytes)
            {
                throw new InvalidDataException("A durable filehandle log record ends inside a string length.");
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(position, StringLengthBytes));
            position += StringLengthBytes;
            if (payload.Length - position < length)
            {
                throw new InvalidDataException("A durable filehandle log record ends inside a string.");
            }

            string value = Encoding.UTF8.GetString(payload.Slice(position, length));
            position += length;
            return value;
        }

        private static void WriteId(byte[] buffer, ref int position, ulong value)
        {
            BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(position, IdBytes), value);
            position += IdBytes;
        }

        private static void WriteString(byte[] buffer, ref int position, byte[] value)
        {
            if (value.Length > ushort.MaxValue)
            {
                throw new ArgumentException("A durable filehandle record string is longer than " + ushort.MaxValue + " bytes.", nameof(value));
            }

            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(position, StringLengthBytes), (ushort)value.Length);
            position += StringLengthBytes;
            value.CopyTo(buffer, position);
            position += value.Length;
        }
    }
}
