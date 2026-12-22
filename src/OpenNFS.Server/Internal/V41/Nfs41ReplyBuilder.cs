namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Accumulates encoded operation results and assembles the COMPOUND4res bytes, tracking the encoded size
    /// so the executor can enforce the session's reply limits.
    /// </summary>
    internal sealed class Nfs41ReplyBuilder
    {
        private readonly byte[] _Tag;
        private readonly List<byte[]> _Results = new List<byte[]>();
        private uint _ResultBytes;

        internal Nfs41ReplyBuilder(byte[] tag)
        {
            ArgumentNullException.ThrowIfNull(tag);
            _Tag = tag;
        }

        /// <summary>The encoded size of the COMPOUND4res built so far.</summary>
        internal uint Size => 4U + 4U + (uint)((_Tag.Length + 3) & ~3) + 4U + _ResultBytes;

        internal int Count => _Results.Count;

        internal static byte[] Encode(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            return writer.ToArray();
        }

        internal void Add(nfs_resop4 result)
        {
            AddEncoded(Encode(result));
        }

        internal void AddEncoded(byte[] encoded)
        {
            ArgumentNullException.ThrowIfNull(encoded);
            _Results.Add(encoded);
            _ResultBytes += (uint)encoded.Length;
        }

        internal byte[] Build(nfsstat4 status)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteInt32((int)status);
            writer.WriteVariableOpaque(_Tag);
            writer.WriteUInt32((uint)_Results.Count);
            for (int index = 0; index < _Results.Count; index++)
            {
                writer.WriteFixedOpaque(_Results[index]);
            }

            return writer.ToArray();
        }
    }
}
