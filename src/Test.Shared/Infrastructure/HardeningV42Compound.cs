namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Xdr;
    using V41 = OpenNFS.Protocol.V41.Generated;
    using V42 = OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// A minor version 2 COMPOUND mixing NFSv4.1 operations (encoded with the NFSv4.1 types, which RFC 7862 keeps unchanged)
    /// and the operations NFSv4.2 adds (encoded with the NFSv4.2 types). The reply is decoded with the NFSv4.2 types.
    /// </summary>
    internal sealed class HardeningV42Compound
    {
        private readonly List<byte[]> _Operations = new List<byte[]>();

        internal int Count => _Operations.Count;

        internal HardeningV42Compound Add(V41.nfs_argop4 operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            XdrWriter writer = new XdrWriter();
            operation.WriteTo(writer);
            _Operations.Add(writer.ToArray());
            return this;
        }

        internal HardeningV42Compound Add(V42.nfs_argop4 operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            XdrWriter writer = new XdrWriter();
            operation.WriteTo(writer);
            _Operations.Add(writer.ToArray());
            return this;
        }

        /// <summary>Adds raw operation bytes, for an operation number no minor version defines.</summary>
        internal HardeningV42Compound AddRaw(byte[] operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            _Operations.Add(operation);
            return this;
        }

        internal byte[] Encode(uint minorVersion)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes("v42"));
            writer.WriteUInt32(minorVersion);
            writer.WriteUInt32((uint)_Operations.Count);
            for (int index = 0; index < _Operations.Count; index++)
            {
                writer.WriteFixedOpaque(_Operations[index]);
            }

            return writer.ToArray();
        }

        internal async Task<V42.COMPOUND4res> SendAsync(Nfs41WireTestClient client, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            byte[] reply = await client.SendRawCompoundAsync(Encode(2U), cancellationToken).ConfigureAwait(false);
            XdrReader reader = new XdrReader(reply);
            V42.COMPOUND4res result = V42.COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return result;
        }

        /// <summary>
        /// Every nfs_resop4 arm starts with the operation's nfsstat4 (RFC 8881 Section 16.2, RFC 7862 Section 15), so the
        /// status is the word after the operation number.
        /// </summary>
        internal static V42.nfsstat4 StatusOf(V42.nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            XdrReader reader = new XdrReader(writer.ToArray());
            _ = reader.ReadUInt32();
            return (V42.nfsstat4)reader.ReadInt32();
        }

        internal static void ExpectStatus(V42.COMPOUND4res result, int index, V42.nfsstat4 expected, string label)
        {
            ArgumentNullException.ThrowIfNull(result);
            V42.nfs_resop4[] results = result.resarray ?? Array.Empty<V42.nfs_resop4>();
            if (index >= results.Length)
            {
                throw new InvalidOperationException(label + ": expected operation " + index + " to return " + expected + " but the reply has " + results.Length + " results " + Describe(result) + ".");
            }

            V42.nfsstat4 actual = StatusOf(results[index]);
            if (actual != expected)
            {
                throw new InvalidOperationException(label + ": expected operation " + index + " (" + results[index].resop + ") to return " + expected + " but got " + actual + " " + Describe(result) + ".");
            }
        }

        internal static void ExpectFinal(V42.COMPOUND4res result, V42.nfsstat4 expected, string label)
        {
            ArgumentNullException.ThrowIfNull(result);
            if (result.status != expected)
            {
                throw new InvalidOperationException(label + ": expected COMPOUND status " + expected + " but got " + result.status + " " + Describe(result) + ".");
            }

            ExpectStatus(result, (result.resarray?.Length ?? 0) - 1, expected, label);
        }

        internal static string Describe(V42.COMPOUND4res result)
        {
            V42.nfs_resop4[] results = result.resarray ?? Array.Empty<V42.nfs_resop4>();
            string[] parts = new string[results.Length];
            for (int index = 0; index < results.Length; index++)
            {
                parts[index] = results[index].resop + "=" + StatusOf(results[index]);
            }

            return "[" + string.Join(", ", parts) + "]";
        }
    }
}
