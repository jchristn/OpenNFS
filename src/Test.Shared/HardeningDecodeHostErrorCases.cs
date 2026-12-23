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
    /// a host path cannot hold, attributes a READDIR entry cannot encode, and host permission errors are NFS statuses, never
    /// an exception the connection loop turns into SYSTEM_ERR.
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
        private const int Nfs3ErrAcces = 13;

        /// <summary>Why the host-permission case cannot run here, or null when it can.</summary>
        internal static string? PermissionSkipReason
        {
            get
            {
                if (OperatingSystem.IsWindows())
                {
                    return "Removing read permission with a Unix file mode needs Linux or macOS.";
                }

                if (string.Equals(Environment.UserName, "root", StringComparison.Ordinal))
                {
                    return "The superuser can read a file without read permission, so no permission error would occur.";
                }

                return null;
            }
        }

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
            // Every bit includes time_access_set and time_modify_set, which are write-only: RFC 7530 5.5 and 16.24.4 make
            // asking for them NFS4ERR_INVAL.
            ExpectStatus(status, "NFSv4.0 READDIR asking for every attribute", 0, Nfs4ErrAttrNotSupp, Nfs4ErrInval);
        }

        internal static async Task HostPermissionErrorsAreAccesAsync(CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            string file = Path.Combine(harness.ExportSource, "hello.txt");
            string directory = Path.Combine(harness.ExportSource, "dir");
            UnixFileMode fileMode = File.GetUnixFileMode(file);
            UnixFileMode directoryMode = File.GetUnixFileMode(directory);
            try
            {
                File.SetUnixFileMode(file, UnixFileMode.None);
                File.SetUnixFileMode(directory, UnixFileMode.UserWrite | UnixFileMode.UserExecute);

                // READ of a file the server process cannot open (RFC 1813 Section 3.3.6: NFS3ERR_ACCES).
                XdrWriter read = new XdrWriter();
                read.WriteVariableOpaque(harness.FileHandle);
                read.WriteUInt64(0UL);
                read.WriteUInt32(16U);
                // AUTH_NONE: an AUTH_SYS uid 0 caller is the owner the server reports and gets the RFC 1813 4.4 owner override.
                RpcMessageEnvelope readReply = await HardeningDecodeHarness.CallAsync(
                    token => harness.NfsV3(harness.CreateCall(NfsProgram, 3U, 6U, read.ToArray(), RpcAuthenticationCodec.CreateNone()), token),
                    "NFSv3 READ of an unreadable file",
                    cancellationToken).ConfigureAwait(false);
                HardeningDecodeProgramCases.ExpectAccept(readReply, accept_stat.SUCCESS, "NFSv3 READ of an unreadable file");
                int readStatus = new XdrReader(readReply.ProcedurePayload).ReadInt32();
                ExpectStatus(readStatus, "NFSv3 READ of an unreadable file", Nfs3ErrAcces);

                // RMDIR of a directory the server cannot list to see whether it is empty (RFC 1813 Section 3.3.13).
                XdrWriter rmdir = new XdrWriter();
                rmdir.WriteVariableOpaque(harness.RootHandle);
                rmdir.WriteString("dir");
                int rmdirStatus = await CallNfs3Async(harness, 13U, rmdir.ToArray(), "NFSv3 RMDIR of an unlistable directory", cancellationToken).ConfigureAwait(false);
                ExpectStatus(rmdirStatus, "NFSv3 RMDIR of an unlistable directory", Nfs3ErrAcces);

                // READDIRPLUS of that directory: the handler does not map the error itself, the procedure base does.
                XdrWriter lookup = new XdrWriter();
                lookup.WriteVariableOpaque(harness.RootHandle);
                lookup.WriteString("dir");
                RpcMessageEnvelope lookupReply = await CallNfs3ReplyAsync(harness, 3U, lookup.ToArray(), "NFSv3 LOOKUP of an unlistable directory", cancellationToken).ConfigureAwait(false);
                XdrReader lookupReader = new XdrReader(lookupReply.ProcedurePayload);
                if (lookupReader.ReadInt32() != 0)
                {
                    throw new InvalidOperationException("NFSv3 LOOKUP of a directory without read permission must still succeed.");
                }

                byte[] directoryHandle = lookupReader.ReadVariableOpaque();
                XdrWriter readDirPlus = new XdrWriter();
                readDirPlus.WriteVariableOpaque(directoryHandle);
                readDirPlus.WriteUInt64(0UL);
                readDirPlus.WriteFixedOpaque(new byte[8]);
                readDirPlus.WriteUInt32(4096U);
                readDirPlus.WriteUInt32(8192U);
                int readDirPlusStatus = await CallNfs3Async(harness, 17U, readDirPlus.ToArray(), "NFSv3 READDIRPLUS of an unlistable directory", cancellationToken).ConfigureAwait(false);
                ExpectStatus(readDirPlusStatus, "NFSv3 READDIRPLUS of an unlistable directory", Nfs3ErrAcces);
            }
            finally
            {
                File.SetUnixFileMode(file, fileMode);
                File.SetUnixFileMode(directory, directoryMode);
            }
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

        private static async Task<int> CallNfs3Async(HardeningDecodeHarness harness, uint procedure, byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await CallNfs3ReplyAsync(harness, procedure, payload, context, cancellationToken).ConfigureAwait(false);
            return new XdrReader(reply.ProcedurePayload).ReadInt32();
        }

        private static async Task<RpcMessageEnvelope> CallNfs3ReplyAsync(HardeningDecodeHarness harness, uint procedure, byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope request = harness.CreateCall(NfsProgram, 3U, procedure, payload);
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => harness.NfsV3(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, context);
            return reply;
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
