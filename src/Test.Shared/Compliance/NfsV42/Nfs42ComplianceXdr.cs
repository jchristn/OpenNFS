namespace Test.Shared.Compliance
{
    using System;
    using System.Text;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Hand-encodes single NFSv4.x COMPOUND operations (operation number and arguments, RFC 5662 and RFC 7863 XDR) so the
    /// compliance cases can send operations whose argument types are complex. Every encoding is checked by decoding it
    /// with the generated <see cref="nfs_argop4"/> codec (<see cref="Op"/> throws when it does not decode exactly).
    /// </summary>
    internal static class Nfs42ComplianceXdr
    {
        /// <summary>A stateid no server issued: seqid 1, other 0xAB (12 bytes).</summary>
        internal static readonly byte[] BogusStateIdOther = new byte[] { 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB };

        /// <summary>
        /// Encodes one operation and checks it with the generated decoder.
        /// </summary>
        /// <param name="operation">Operation number.</param>
        /// <param name="arguments">Writes the arguments; null for a void argument.</param>
        /// <returns>The operation bytes.</returns>
        /// <exception cref="InvalidOperationException">The generated decoder does not read the bytes back exactly.</exception>
        internal static byte[] Op(nfs_opnum4 operation, Action<XdrWriter>? arguments)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32((uint)operation);
            arguments?.Invoke(writer);
            byte[] bytes = writer.ToArray();
            XdrReader reader = new XdrReader(bytes);
            nfs_argop4 decoded = nfs_argop4.ReadFrom(reader);
            if (reader.Position != bytes.Length || decoded.argop != operation)
            {
                throw new InvalidOperationException("The hand-encoded " + operation + " arguments do not match the RFC 7863 XDR.");
            }

            return bytes;
        }

        /// <summary>Encodes a typed operation.</summary>
        /// <param name="operation">Operation.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] Encode(nfs_argop4 operation)
        {
            XdrWriter writer = new XdrWriter();
            operation.WriteTo(writer);
            return writer.ToArray();
        }

        internal static void StateId(XdrWriter writer, uint seqid, byte[] other)
        {
            writer.WriteUInt32(seqid);
            writer.WriteFixedOpaque(other);
        }

        internal static void BogusStateId(XdrWriter writer)
        {
            StateId(writer, 1U, BogusStateIdOther);
        }

        internal static void AnonymousStateId(XdrWriter writer)
        {
            StateId(writer, 0U, new byte[12]);
        }

        internal static void Text(XdrWriter writer, string value)
        {
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(value));
        }

        internal static void Bitmap(XdrWriter writer, params uint[] words)
        {
            writer.WriteUInt32((uint)words.Length);
            for (int index = 0; index < words.Length; index++)
            {
                writer.WriteUInt32(words[index]);
            }
        }

        internal static void EmptyAttributes(XdrWriter writer)
        {
            Bitmap(writer);
            writer.WriteVariableOpaque(Array.Empty<byte>());
        }

        internal static void LockOwner(XdrWriter writer, ulong clientId, string owner)
        {
            writer.WriteUInt64(clientId);
            Text(writer, owner);
        }
    }
}
