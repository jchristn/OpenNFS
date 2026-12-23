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
    /// Raw NFSv3, MOUNT v3, NLM v4, and NFSv4.x calls for the export-confinement cases, sent through the in-process
    /// <see cref="HardeningDecodeHarness"/> handlers the way the shared connection loop calls them.
    /// </summary>
    internal static class HardeningConfineWire
    {
        internal const uint Nfs3Getattr = 1U;
        internal const uint Nfs3Setattr = 2U;
        internal const uint Nfs3Lookup = 3U;
        internal const uint Nfs3Readlink = 5U;
        internal const uint Nfs3Read = 6U;
        internal const uint Nfs3Write = 7U;
        internal const uint Nfs3Create = 8U;
        internal const uint Nfs3Mkdir = 9U;
        internal const uint Nfs3Symlink = 10U;
        internal const uint Nfs3Remove = 12U;
        internal const uint Nfs3Rmdir = 13U;
        internal const uint Nfs3Rename = 14U;
        internal const uint Nfs3Link = 15U;
        internal const uint Nfs3Readdir = 16U;

        internal const int Nfs3Ok = 0;
        internal const int Nfs3ErrNoEnt = 2;
        internal const int Nfs3ErrExist = 17;
        internal const int Nfs3ErrNotDir = 20;
        internal const int Nfs3ErrStale = 70;
        internal const int Nfs3ErrBadHandle = 10001;

        internal const uint Nfs4OpGetAttr = 9U;
        internal const uint Nfs4OpGetFh = 10U;
        internal const uint Nfs4OpLink = 11U;
        internal const uint Nfs4OpLookup = 15U;
        internal const uint Nfs4OpCreate = 6U;
        internal const uint Nfs4OpOpen = 18U;
        internal const uint Nfs4OpPutFh = 22U;
        internal const uint Nfs4OpRead = 25U;
        internal const uint Nfs4OpReadDir = 26U;
        internal const uint Nfs4OpReadLink = 27U;
        internal const uint Nfs4OpRemove = 28U;
        internal const uint Nfs4OpRename = 29U;
        internal const uint Nfs4OpSaveFh = 32U;
        internal const uint Nfs4OpSetAttr = 34U;
        internal const uint Nfs4OpWrite = 38U;
        internal const uint Nfs4OpReclaimComplete = 58U;
        internal const uint Nfs4OpReadPlus = 68U;

        internal const int Nfs4Ok = 0;
        internal const int Nfs4ErrNoEnt = 2;
        internal const int Nfs4ErrNotDir = 20;
        internal const int Nfs4ErrStale = 70;
        internal const int Nfs4ErrBadHandle = 10001;
        internal const int Nfs4ErrSymlink = 10029;
        internal const int Nfs4ErrBadName = 10041;

        internal const uint MountProgram = 100005U;
        internal const uint MountVersion = 3U;
        internal const uint MountMnt = 1U;
        internal const int MountOk = 0;
        internal const int MountErrNoEnt = 2;

        internal const uint NlmProgram = 100021U;
        internal const uint NlmVersion = 4U;
        internal const uint NlmTest = 1U;
        internal const uint NlmLock = 2U;
        internal const uint NlmUnlock = 4U;
        internal const int NlmGranted = 0;
        internal const int NlmStaleFh = 7;

        private const int Fattr3Length = 84;
        private const int Fattr3FileIdOffset = 52;

        /// <summary>
        /// Sends an NFSv3 call and returns a reader positioned at the reply's status.
        /// </summary>
        internal static async Task<XdrReader> V3Async(HardeningDecodeHarness harness, uint procedure, Action<XdrWriter> writeArguments, string context, CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            writeArguments(writer);
            RpcMessageEnvelope request = harness.CreateCall(100003U, 3U, procedure, writer.ToArray());
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => harness.NfsV3(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, context);
            return new XdrReader(reply.ProcedurePayload);
        }

        internal static async Task<int> V3StatusAsync(HardeningDecodeHarness harness, uint procedure, Action<XdrWriter> writeArguments, string context, CancellationToken cancellationToken)
        {
            XdrReader reader = await V3Async(harness, procedure, writeArguments, context, cancellationToken).ConfigureAwait(false);
            return reader.ReadInt32();
        }

        /// <summary>
        /// NFSv3 LOOKUP; returns the object handle, or null with the status in <paramref name="status"/>.
        /// </summary>
        internal static async Task<byte[]?> V3LookupAsync(HardeningDecodeHarness harness, byte[] directory, string name, HardeningConfineStatus status, CancellationToken cancellationToken)
        {
            XdrReader reader = await V3Async(
                harness,
                Nfs3Lookup,
                writer =>
                {
                    writer.WriteVariableOpaque(directory);
                    writer.WriteString(name);
                },
                "NFSv3 LOOKUP \"" + name + "\"",
                cancellationToken).ConfigureAwait(false);
            status.Value = reader.ReadInt32();
            return status.Value == Nfs3Ok ? reader.ReadVariableOpaque() : null;
        }

        /// <summary>
        /// NFSv3 GETATTR; returns the fileid, or null when the status is not NFS3_OK (the status is in <paramref name="status"/>).
        /// </summary>
        internal static async Task<ulong?> V3FileIdAsync(HardeningDecodeHarness harness, byte[] handle, HardeningConfineStatus status, CancellationToken cancellationToken)
        {
            XdrReader reader = await V3Async(harness, Nfs3Getattr, writer => writer.WriteVariableOpaque(handle), "NFSv3 GETATTR", cancellationToken).ConfigureAwait(false);
            status.Value = reader.ReadInt32();
            if (status.Value != Nfs3Ok)
            {
                return null;
            }

            byte[] attributes = reader.ReadFixedOpaque(Fattr3Length);
            return new XdrReader(attributes.AsMemory(Fattr3FileIdOffset)).ReadUInt64();
        }

        /// <summary>
        /// NFSv3 READ of up to 4096 bytes at offset 0; returns the data, or null when the status is not NFS3_OK.
        /// </summary>
        internal static async Task<byte[]?> V3ReadAsync(HardeningDecodeHarness harness, byte[] handle, HardeningConfineStatus status, CancellationToken cancellationToken)
        {
            XdrReader reader = await V3Async(
                harness,
                Nfs3Read,
                writer =>
                {
                    writer.WriteVariableOpaque(handle);
                    writer.WriteUInt64(0UL);
                    writer.WriteUInt32(4096U);
                },
                "NFSv3 READ",
                cancellationToken).ConfigureAwait(false);
            status.Value = reader.ReadInt32();
            if (status.Value != Nfs3Ok)
            {
                return null;
            }

            SkipPostOpAttributes(reader);
            reader.ReadUInt32();
            reader.ReadBoolean();
            return reader.ReadVariableOpaque();
        }

        /// <summary>
        /// NFSv3 READLINK; returns the link text, or null when the status is not NFS3_OK.
        /// </summary>
        internal static async Task<string?> V3ReadLinkAsync(HardeningDecodeHarness harness, byte[] handle, HardeningConfineStatus status, CancellationToken cancellationToken)
        {
            XdrReader reader = await V3Async(harness, Nfs3Readlink, writer => writer.WriteVariableOpaque(handle), "NFSv3 READLINK", cancellationToken).ConfigureAwait(false);
            status.Value = reader.ReadInt32();
            if (status.Value != Nfs3Ok)
            {
                return null;
            }

            SkipPostOpAttributes(reader);
            return reader.ReadString();
        }

        /// <summary>
        /// Writes an NFSv3 sattr3 that sets the given fields and leaves the others unchanged.
        /// </summary>
        internal static void WriteSetAttributes(XdrWriter writer, uint? mode, ulong? size, bool setModificationTimeToServer)
        {
            writer.WriteBoolean(mode.HasValue);
            if (mode.HasValue)
            {
                writer.WriteUInt32(mode.Value);
            }

            writer.WriteBoolean(false);
            writer.WriteBoolean(false);
            writer.WriteBoolean(size.HasValue);
            if (size.HasValue)
            {
                writer.WriteUInt64(size.Value);
            }

            writer.WriteUInt32(0U);
            writer.WriteUInt32(setModificationTimeToServer ? 1U : 0U);
        }

        internal static void SkipPostOpAttributes(XdrReader reader)
        {
            if (reader.ReadBoolean())
            {
                reader.ReadFixedOpaque(Fattr3Length);
            }
        }

        /// <summary>
        /// MOUNT v3 MNT; returns the root handle, or null with the status in <paramref name="status"/>.
        /// </summary>
        internal static async Task<byte[]?> MountAsync(HardeningDecodeHarness harness, string path, HardeningConfineStatus status, CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteString(path);
            RpcMessageEnvelope request = harness.CreateCall(MountProgram, MountVersion, MountMnt, writer.ToArray());
            string context = "MOUNT MNT \"" + path + "\"";
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => harness.Mount(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, context);
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            status.Value = reader.ReadInt32();
            return status.Value == MountOk ? reader.ReadVariableOpaque() : null;
        }

        /// <summary>
        /// NLM v4 LOCK (non-blocking, exclusive) of bytes 0-9 of the handle's file; returns the nlm4_stats value.
        /// </summary>
        internal static Task<int> NlmLockAsync(Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nlm, byte[] handle, CancellationToken cancellationToken)
        {
            return NlmAsync(nlm, NlmLock, handle, cancellationToken);
        }

        /// <summary>
        /// NLM v4 TEST (exclusive) of bytes 0-9 of the handle's file; returns the nlm4_stats value.
        /// </summary>
        internal static Task<int> NlmTestAsync(Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nlm, byte[] handle, CancellationToken cancellationToken)
        {
            return NlmAsync(nlm, NlmTest, handle, cancellationToken);
        }

        /// <summary>
        /// NLM v4 UNLOCK of bytes 0-9 of the handle's file; returns the nlm4_stats value.
        /// </summary>
        internal static Task<int> NlmUnlockAsync(Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nlm, byte[] handle, CancellationToken cancellationToken)
        {
            return NlmAsync(nlm, NlmUnlock, handle, cancellationToken);
        }

        /// <summary>
        /// Sends one NFSv4.x COMPOUND (after the session's SEQUENCE for v4.1 and v4.2) and returns its reply.
        /// </summary>
        internal static Task<HardeningDecodeCompoundReply> V4Async(HardeningDecodeCompoundSession session, string context, CancellationToken cancellationToken, params byte[][] operations)
        {
            List<byte[]> all = session.Prefix();
            all.AddRange(operations);
            return session.SendAsync(all, context, cancellationToken);
        }

        /// <summary>
        /// Returns the status of the operation at <paramref name="index"/> of the caller's operations (after the SEQUENCE
        /// prefix), or null when the COMPOUND stopped before it.
        /// </summary>
        internal static int? StatusOf(HardeningDecodeCompoundSession session, HardeningDecodeCompoundReply reply, int index)
        {
            int position = index + (session.MinorVersion > 0U ? 1 : 0);
            return position < reply.Statuses.Count ? reply.Statuses[position] : null;
        }

        /// <summary>
        /// Returns the reader of the result body of the operation at <paramref name="index"/> of the caller's operations.
        /// </summary>
        internal static XdrReader BodyOf(HardeningDecodeCompoundSession session, HardeningDecodeCompoundReply reply, int index)
        {
            return reply.ReaderAt(index + (session.MinorVersion > 0U ? 1 : 0));
        }

        internal static byte[] PutFh(byte[] handle)
        {
            return HardeningDecodeCompoundFuzz.EncodePutFileHandle(handle);
        }

        internal static byte[] Op(uint opcode, Action<XdrWriter> writeArguments)
        {
            return HardeningDecodeCompoundFuzz.EncodeOperation(opcode, writeArguments);
        }

        internal static byte[] Lookup(string name)
        {
            return Op(Nfs4OpLookup, writer => writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(name)));
        }

        internal static byte[] Remove(string name)
        {
            return Op(Nfs4OpRemove, writer => writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(name)));
        }

        internal static byte[] ReclaimComplete()
        {
            return Op(Nfs4OpReclaimComplete, writer => writer.WriteBoolean(false));
        }

        internal static byte[] GetFh()
        {
            return Op(Nfs4OpGetFh, writer => { });
        }

        internal static byte[] SaveFh()
        {
            return Op(Nfs4OpSaveFh, writer => { });
        }

        internal static byte[] ReadLink()
        {
            return Op(Nfs4OpReadLink, writer => { });
        }

        /// <summary>
        /// GETATTR of type and size (bitmap word 0 bits 1 and 4).
        /// </summary>
        internal static byte[] GetAttrTypeAndSize()
        {
            return Op(Nfs4OpGetAttr, writer =>
            {
                writer.WriteUInt32(1U);
                writer.WriteUInt32(0x00000012U);
            });
        }

        /// <summary>
        /// READ of up to 4096 bytes at offset 0 with the anonymous stateid.
        /// </summary>
        internal static byte[] ReadAnonymous()
        {
            return Op(Nfs4OpRead, writer =>
            {
                writer.WriteUInt32(0U);
                writer.WriteFixedOpaque(new byte[12]);
                writer.WriteUInt64(0UL);
                writer.WriteUInt32(4096U);
            });
        }

        /// <summary>
        /// READ_PLUS (NFSv4.2) of up to 4096 bytes at offset 0 with the anonymous stateid.
        /// </summary>
        internal static byte[] ReadPlusAnonymous()
        {
            return Op(Nfs4OpReadPlus, writer =>
            {
                writer.WriteUInt32(0U);
                writer.WriteFixedOpaque(new byte[12]);
                writer.WriteUInt64(0UL);
                writer.WriteUInt32(4096U);
            });
        }

        /// <summary>
        /// WRITE of the bytes at offset 0, FILE_SYNC, with the anonymous stateid.
        /// </summary>
        internal static byte[] WriteAnonymous(byte[] data)
        {
            return Op(Nfs4OpWrite, writer =>
            {
                writer.WriteUInt32(0U);
                writer.WriteFixedOpaque(new byte[12]);
                writer.WriteUInt64(0UL);
                writer.WriteUInt32(2U);
                writer.WriteVariableOpaque(data);
            });
        }

        /// <summary>
        /// SETATTR of size 0 with the anonymous stateid (bitmap word 0 bit 4).
        /// </summary>
        internal static byte[] SetAttrSizeZero()
        {
            return Op(Nfs4OpSetAttr, writer =>
            {
                writer.WriteUInt32(0U);
                writer.WriteFixedOpaque(new byte[12]);
                writer.WriteUInt32(1U);
                writer.WriteUInt32(0x00000010U);
                XdrWriter values = new XdrWriter();
                values.WriteUInt64(0UL);
                writer.WriteVariableOpaque(values.ToArray());
            });
        }

        /// <summary>
        /// CREATE of a directory with no attributes.
        /// </summary>
        internal static byte[] CreateDirectory(string name)
        {
            return Op(Nfs4OpCreate, writer =>
            {
                writer.WriteUInt32(2U);
                writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(name));
                writer.WriteUInt32(0U);
                writer.WriteVariableOpaque(Array.Empty<byte>());
            });
        }

        /// <summary>
        /// RENAME from the saved filehandle's directory to the current filehandle's directory.
        /// </summary>
        internal static byte[] Rename(string oldName, string newName)
        {
            return Op(Nfs4OpRename, writer =>
            {
                writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(oldName));
                writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(newName));
            });
        }

        /// <summary>
        /// LINK of the saved filehandle into the current filehandle's directory.
        /// </summary>
        internal static byte[] Link(string newName)
        {
            return Op(Nfs4OpLink, writer => writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(newName)));
        }

        /// <summary>
        /// READDIR from cookie 0 asking for no attributes.
        /// </summary>
        internal static byte[] ReadDir()
        {
            return Op(Nfs4OpReadDir, writer =>
            {
                writer.WriteUInt64(0UL);
                writer.WriteFixedOpaque(new byte[8]);
                writer.WriteUInt32(8192U);
                writer.WriteUInt32(65536U);
                writer.WriteUInt32(0U);
            });
        }

        /// <summary>
        /// OPEN with CLAIM_NULL for <paramref name="name"/>, read and write access, UNCHECKED4 create when
        /// <paramref name="create"/> is true. The client id in the owner is used by NFSv4.0 and ignored by v4.1.
        /// </summary>
        internal static byte[] Open(string name, bool create, ulong clientId)
        {
            return Op(Nfs4OpOpen, writer =>
            {
                writer.WriteUInt32(0U);
                writer.WriteUInt32(3U);
                writer.WriteUInt32(0U);
                writer.WriteUInt64(clientId);
                writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("confine-owner"));
                writer.WriteUInt32(create ? 1U : 0U);
                if (create)
                {
                    writer.WriteUInt32(0U);
                    writer.WriteUInt32(0U);
                    writer.WriteVariableOpaque(Array.Empty<byte>());
                }

                writer.WriteUInt32(0U);
                writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(name));
            });
        }

        /// <summary>
        /// Reads the handle from a GETFH result body.
        /// </summary>
        internal static byte[] ReadHandle(XdrReader body)
        {
            return body.ReadVariableOpaque();
        }

        internal static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static void ExpectStatus(int? actual, string context, params int[] allowed)
        {
            if (actual.HasValue)
            {
                foreach (int value in allowed)
                {
                    if (actual.Value == value)
                    {
                        return;
                    }
                }
            }

            throw new InvalidOperationException(context + " must be one of " + string.Join(", ", allowed) + ", got " + (actual.HasValue ? actual.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no result") + ".");
        }

        private static async Task<int> NlmAsync(Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nlm, uint procedure, byte[] handle, CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("cookie"));
            if (procedure == NlmLock)
            {
                writer.WriteBoolean(false);
            }

            if (procedure != NlmUnlock)
            {
                writer.WriteBoolean(true);
            }

            writer.WriteString("confine-client");
            writer.WriteVariableOpaque(handle);
            writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("confine-owner"));
            writer.WriteInt32(4242);
            writer.WriteUInt64(0UL);
            writer.WriteUInt64(10UL);
            if (procedure == NlmLock)
            {
                writer.WriteBoolean(false);
                writer.WriteInt32(1);
            }

            RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                xid: 0x434E4600U + procedure,
                program: NlmProgram,
                version: NlmVersion,
                procedure: procedure,
                credential: HardeningDecodeHarness.CreateAuthSys(),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: writer.ToArray());
            string context = "NLM v4 procedure " + procedure;
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => nlm(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, context);
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            reader.ReadVariableOpaque();
            return reader.ReadInt32();
        }
    }
}
