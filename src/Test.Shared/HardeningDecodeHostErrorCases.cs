namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decode-hardening regression cases over a <see cref="OpenNFS.Server.FileSystems.LocalNfsFileSystem"/> export: names
    /// a host path cannot hold, attributes a READDIR entry cannot encode are NFS statuses, never an exception the connection
    /// loop turns into SYSTEM_ERR.
    /// </summary>
    internal static class HardeningDecodeHostErrorCases
    {
        private const uint NfsProgram = 100003U;
        private const uint Nfs4OpCreate = 6U;
        private const uint Nfs4OpLookup = 15U;
        private const uint Nfs4OpOpen = 18U;
        private const uint Nfs4OpPutRootFh = 24U;
        private const uint Nfs4OpReadDir = 26U;
        private const uint Nfs4OpRemove = 28U;
        private const int Nfs4ErrBadName = 10041;
        private const int Nfs4ErrInval = 22;
        private const int Nfs4ErrNoEnt = 2;
        private const int Nfs4ErrAttrNotSupp = 10032;

        internal static async Task NamesTheHostCannotHoldAreBadNameAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            string[] names = new string[] { "a\0b", "\0", " ", "\t " };
            foreach (string name in names)
            {
                string shown = name.Replace("\0", "\\0", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
                byte[] encodedName = Encoding.UTF8.GetBytes(name);

                int create = await RunSecondOperationAsync(
                    harness,
                    HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpCreate, writer =>
                    {
                        writer.WriteUInt32(2U);
                        writer.WriteVariableOpaque(encodedName);
                        writer.WriteUInt32(0U);
                        writer.WriteVariableOpaque(Array.Empty<byte>());
                    }),
                    Nfs4OpCreate,
                    "NFSv4.0 CREATE of a directory named \"" + shown + "\"",
                    cancellationToken).ConfigureAwait(false);
                ExpectStatus(create, "NFSv4.0 CREATE of a directory named \"" + shown + "\"", Nfs4ErrBadName, Nfs4ErrInval);

                int remove = await RunSecondOperationAsync(
                    harness,
                    HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpRemove, writer => writer.WriteVariableOpaque(encodedName)),
                    Nfs4OpRemove,
                    "NFSv4.0 REMOVE of \"" + shown + "\"",
                    cancellationToken).ConfigureAwait(false);
                ExpectStatus(remove, "NFSv4.0 REMOVE of \"" + shown + "\"", Nfs4ErrBadName, Nfs4ErrInval, Nfs4ErrNoEnt);

                int open = await RunSecondOperationAsync(
                    harness,
                    HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpOpen, writer =>
                    {
                        writer.WriteUInt32(0U);
                        writer.WriteUInt32(1U);
                        writer.WriteUInt32(0U);
                        writer.WriteUInt64(1UL);
                        writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("owner"));
                        writer.WriteUInt32(0U);
                        writer.WriteUInt32(0U);
                        writer.WriteVariableOpaque(encodedName);
                    }),
                    Nfs4OpOpen,
                    "NFSv4.0 OPEN of \"" + shown + "\"",
                    cancellationToken).ConfigureAwait(false);
                ExpectStatus(open, "NFSv4.0 OPEN of \"" + shown + "\"", Nfs4ErrBadName, Nfs4ErrInval, Nfs4ErrNoEnt);

                int lookup = await RunSecondOperationAsync(
                    harness,
                    HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpLookup, writer => writer.WriteVariableOpaque(encodedName)),
                    Nfs4OpLookup,
                    "NFSv4.0 LOOKUP of \"" + shown + "\"",
                    cancellationToken).ConfigureAwait(false);
                ExpectStatus(lookup, "NFSv4.0 LOOKUP of \"" + shown + "\"", Nfs4ErrBadName, Nfs4ErrInval, Nfs4ErrNoEnt);
            }

            string[] created = Directory.GetFileSystemEntries(harness.ExportSource);
            if (created.Length != 2)
            {
                throw new InvalidOperationException("No entry may be created for a refused name; the export holds " + created.Length + " entries.");
            }
        }

        internal static async Task ReadDirAttributesItCannotEncodeAreAStatusAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);

            // Every bit of three bitmap words: attributes past the ones this server encodes for each entry.
            int status = await RunSecondOperationAsync(
                harness,
                HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpReadDir, writer =>
                {
                    writer.WriteUInt64(0UL);
                    writer.WriteFixedOpaque(new byte[8]);
                    writer.WriteUInt32(65536U);
                    writer.WriteUInt32(65536U);
                    writer.WriteUInt32(3U);
                    writer.WriteUInt32(0xFFFFFFFFU);
                    writer.WriteUInt32(0xFFFFFFFFU);
                    writer.WriteUInt32(0xFFFFFFFFU);
                }),
                Nfs4OpReadDir,
                "NFSv4.0 READDIR asking for every attribute",
                cancellationToken).ConfigureAwait(false);
            ExpectStatus(status, "NFSv4.0 READDIR asking for every attribute", 0, Nfs4ErrAttrNotSupp);
        }

        private static async Task<int> RunSecondOperationAsync(
            HardeningDecodeHarness harness,
            byte[] operation,
            uint opcode,
            string context,
            CancellationToken cancellationToken)
        {
            List<byte[]> operations = new List<byte[]>
            {
                HardeningDecodeCompoundFuzz.EncodeOperation(Nfs4OpPutRootFh, writer => { }),
                operation,
            };
            RpcMessageEnvelope request = harness.CreateCall(NfsProgram, 4U, 1U, HardeningDecodeCompoundFuzz.EncodeCompound(Array.Empty<byte>(), 0U, 2U, operations));
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => harness.Nfs40(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, context);

            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            reader.ReadInt32();
            reader.ReadVariableOpaque();
            uint count = reader.ReadUInt32();
            if (count != 2U)
            {
                throw new InvalidOperationException(context + ": expected two results, got " + count + ".");
            }

            uint first = reader.ReadUInt32();
            int firstStatus = reader.ReadInt32();
            if (first != Nfs4OpPutRootFh || firstStatus != 0)
            {
                throw new InvalidOperationException(context + ": PUTROOTFH must succeed, got opcode " + first + " status " + firstStatus + ".");
            }

            uint second = reader.ReadUInt32();
            if (second != opcode)
            {
                throw new InvalidOperationException(context + ": the second result must be opcode " + opcode + ", got " + second + ".");
            }

            return reader.ReadInt32();
        }

        private static void ExpectStatus(int actual, string context, params int[] allowed)
        {
            foreach (int status in allowed)
            {
                if (actual == status)
                {
                    return;
                }
            }

            throw new InvalidOperationException(context + " must be status " + string.Join(" or ", allowed) + ", got " + actual + ".");
        }
    }
}
