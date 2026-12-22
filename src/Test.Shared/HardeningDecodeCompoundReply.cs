namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// A COMPOUND4res read with the minor version's grammar: the overall status and, per result, the operation number, its
    /// status, and where the rest of its result starts.
    /// </summary>
    internal sealed class HardeningDecodeCompoundReply
    {
        private readonly byte[] _Payload;

        private HardeningDecodeCompoundReply(byte[] payload, int status, List<uint> opcodes, List<int> statuses, List<int> bodyOffsets)
        {
            _Payload = payload;
            Status = status;
            Opcodes = opcodes;
            Statuses = statuses;
            BodyOffsets = bodyOffsets;
        }

        internal int Status { get; }

        internal IReadOnlyList<uint> Opcodes { get; }

        internal IReadOnlyList<int> Statuses { get; }

        internal IReadOnlyList<int> BodyOffsets { get; }

        /// <summary>
        /// Returns null when the reply payload is not a valid COMPOUND4res.
        /// </summary>
        internal static HardeningDecodeCompoundReply? Parse(RpcMessageEnvelope reply, HardeningDecodeXdrGrammar grammar)
        {
            byte[] payload = reply.ProcedurePayload.ToArray();
            XdrReader reader = new XdrReader(payload);
            List<uint> opcodes = new List<uint>();
            List<int> statuses = new List<int>();
            List<int> offsets = new List<int>();
            int status;
            try
            {
                status = reader.ReadInt32();
                reader.ReadVariableOpaque();
                uint count = reader.ReadUInt32();
                for (uint index = 0; index < count; index++)
                {
                    int position = reader.Position;
                    XdrReader peek = new XdrReader(payload.AsMemory(position));
                    opcodes.Add(peek.ReadUInt32());
                    statuses.Add(peek.ReadInt32());
                    offsets.Add(position + 8);
                    if (!grammar.TryConsume("nfs_resop4", reader))
                    {
                        return null;
                    }
                }
            }
            catch (XdrDataException)
            {
                return null;
            }

            if (reader.RemainingLength != 0 || !grammar.IsValid("COMPOUND4res", payload))
            {
                return null;
            }

            return new HardeningDecodeCompoundReply(payload, status, opcodes, statuses, offsets);
        }

        internal XdrReader ReaderAt(int index)
        {
            return new XdrReader(_Payload.AsMemory(BodyOffsets[index]));
        }
    }
}
