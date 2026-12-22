namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decode-hardening cases for the NFSv4.0, v4.1, and v4.2 COMPOUND procedure (RFC 7530 Sections 13.1 and 15.2.4,
    /// RFC 8881 Sections 15.1, 16.2.3 and 18.46.3, RFC 7862 Section 15).
    /// </summary>
    internal static class HardeningDecodeCompoundCases
    {
        private const uint OpCreate = 6U;
        private const uint OpGetFh = 10U;
        private const uint OpLock = 12U;
        private const uint OpLookup = 15U;
        private const uint OpOpen = 18U;
        private const uint OpRemove = 28U;
        private const uint OpRename = 29U;
        private const uint OpSaveFh = 32U;
        private const uint OpWrite = 38U;
        private const int Inval = 22;
        private const int BadChar = 10040;
        private const int TooManyOps = 10070;

        internal static Task FuzzV40Async(CancellationToken cancellationToken)
        {
            return FuzzAsync(0U, cancellationToken);
        }

        internal static Task FuzzV41Async(CancellationToken cancellationToken)
        {
            return FuzzAsync(1U, cancellationToken);
        }

        internal static Task FuzzV42Async(CancellationToken cancellationToken)
        {
            return FuzzAsync(2U, cancellationToken);
        }

        internal static Task BadXdrKeepsEarlierResultsAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                List<byte[]> operations = session.Prefix();
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(OpSaveFh, w => { }));
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(OpLookup, w => w.WriteUInt32(100U)));
                HardeningDecodeCompoundReply reply = await session.SendAsync(operations, "LOOKUP whose name is truncated", token).ConfigureAwait(false);
                ExpectStatuses(reply, session.Successes(2, HardeningDecodeCompoundFuzz.BadXdr), session.Name + " LOOKUP whose name is truncated");
                ExpectOpcode(reply, reply.Opcodes.Count - 1, OpLookup, session.Name + " LOOKUP whose name is truncated");
            });
        }

        internal static Task UnknownOperationIsOpIllegalAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                List<uint> illegal = new List<uint> { 0U, 1U, 2U, 9999U, 10043U, 10044U, 10045U, 0xFFFFFFFFU };
                illegal.Add(session.MinorVersion == 0U ? 53U : session.MinorVersion == 1U ? 59U : 72U);
                foreach (uint opcode in illegal)
                {
                    List<byte[]> operations = session.Prefix();
                    operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                    operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(opcode, w => w.WriteUInt32(7U)));
                    string context = session.Name + " operation number " + opcode;
                    HardeningDecodeCompoundReply reply = await session.SendAsync(operations, context, token).ConfigureAwait(false);
                    ExpectStatuses(reply, session.Successes(1, HardeningDecodeCompoundFuzz.OpIllegalStatus), context + " (RFC 7530 Section 15.2.4, RFC 8881 Section 15.1.3.4)");
                    ExpectOpcode(reply, reply.Opcodes.Count - 1, HardeningDecodeCompoundFuzz.OpIllegal, context);
                }
            });
        }

        internal static Task HugeOperationCountAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                // numops 0xFFFFFFFF with two operations present: nothing is allocated from the count, the operations that are
                // present run, and the missing third is NFS4ERR_BADXDR; with a session SEQUENCE answers NFS4ERR_TOO_MANY_OPS
                // because the count exceeds ca_maxoperations (RFC 8881 Section 18.46.3).
                List<byte[]> operations = session.Prefix();
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(OpGetFh, w => { }));
                string context = session.Name + " numops 0xFFFFFFFF";
                HardeningDecodeCompoundReply reply = await session.SendAsync(operations, 0xFFFFFFFFU, context, token).ConfigureAwait(false);
                if (session.MinorVersion == 0U)
                {
                    ExpectStatuses(reply, new int[] { 0, 0, HardeningDecodeCompoundFuzz.BadXdr }, context);
                }
                else
                {
                    ExpectStatuses(reply, new int[] { TooManyOps }, context);
                    ExpectOpcode(reply, 0, HardeningDecodeCompoundFuzz.OpSequence, context);
                }

                // 65 operations, all present: over the session's ca_maxoperations (64).
                List<byte[]> many = session.Prefix();
                while (many.Count < 65)
                {
                    many.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                }

                string manyContext = session.Name + " 65 operations";
                HardeningDecodeCompoundReply manyReply = await session.SendAsync(many, manyContext, token).ConfigureAwait(false);
                if (session.MinorVersion == 0U)
                {
                    ExpectStatuses(manyReply, session.Successes(65, null), manyContext);
                }
                else
                {
                    ExpectStatuses(manyReply, new int[] { TooManyOps }, manyContext);
                }

                if (session.MinorVersion == 0U)
                {
                    // RFC 7530 Section 15.2.4: past the server's limit (1024 operations) the next one is NFS4ERR_RESOURCE.
                    List<byte[]> limit = new List<byte[]>();
                    while (limit.Count < 1030)
                    {
                        limit.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                    }

                    HardeningDecodeCompoundReply limitReply = await session.SendAsync(limit, "v4.0 1030 operations", token).ConfigureAwait(false);
                    ExpectStatuses(limitReply, session.Successes(1024, HardeningDecodeCompoundFuzz.Resource), "v4.0 1030 operations");
                }
            });
        }

        internal static Task OversizedFileHandleIsBadHandleAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                foreach (int length in new int[] { 129, 200, 4096 })
                {
                    List<byte[]> operations = session.Prefix();
                    operations.Add(HardeningDecodeCompoundFuzz.EncodePutFileHandle(new byte[length]));
                    operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(OpGetFh, w => { }));
                    string context = session.Name + " PUTFH of a " + length + "-byte handle";
                    HardeningDecodeCompoundReply reply = await session.SendAsync(operations, context, token).ConfigureAwait(false);
                    ExpectStatuses(reply, session.Successes(0, HardeningDecodeCompoundFuzz.BadHandle), context + " (RFC 7530 Section 13.1.2.1, RFC 8881 Section 15.1.2.1)");
                    ExpectOpcode(reply, reply.Opcodes.Count - 1, HardeningDecodeCompoundFuzz.OpPutFh, context);
                }

                // The same length word without the bytes behind it is a truncated request: NFS4ERR_BADXDR.
                List<byte[]> truncated = session.Prefix();
                truncated.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutFh, w => w.WriteUInt32(129U)));
                HardeningDecodeCompoundReply truncatedReply = await session.SendAsync(truncated, session.Name + " PUTFH length 129 without data", token).ConfigureAwait(false);
                ExpectStatuses(truncatedReply, session.Successes(0, HardeningDecodeCompoundFuzz.BadXdr), session.Name + " PUTFH length 129 without data");

                // A handle within NFS4_FHSIZE that this server never issued.
                List<byte[]> bogus = session.Prefix();
                bogus.Add(HardeningDecodeCompoundFuzz.EncodePutFileHandle(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 1, 2, 3 }));
                HardeningDecodeCompoundReply bogusReply = await session.SendAsync(bogus, session.Name + " PUTFH of a bogus handle", token).ConfigureAwait(false);
                int bogusStatus = bogusReply.Statuses[bogusReply.Statuses.Count - 1];
                if (bogusStatus != HardeningDecodeCompoundFuzz.BadHandle && bogusStatus != 70)
                {
                    throw new InvalidOperationException(session.Name + " PUTFH of a bogus handle must be NFS4ERR_BADHANDLE or NFS4ERR_STALE, got " + bogusStatus + ".");
                }
            });
        }

        internal static Task NonUtf8ComponentIsRejectedAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                byte[] name = new byte[] { 0x66, 0xFF, 0xFE, 0x6F, 0xC0, 0xAF };
                List<KeyValuePair<string, byte[]>> cases = new List<KeyValuePair<string, byte[]>>
                {
                    new KeyValuePair<string, byte[]>("LOOKUP", HardeningDecodeCompoundFuzz.EncodeOperation(OpLookup, w => w.WriteVariableOpaque(name))),
                    new KeyValuePair<string, byte[]>("REMOVE", HardeningDecodeCompoundFuzz.EncodeOperation(OpRemove, w => w.WriteVariableOpaque(name))),
                    new KeyValuePair<string, byte[]>("CREATE", HardeningDecodeCompoundFuzz.EncodeOperation(OpCreate, w =>
                    {
                        w.WriteInt32(2);
                        w.WriteVariableOpaque(name);
                        w.WriteUInt32(0U);
                        w.WriteUInt32(0U);
                    })),
                    new KeyValuePair<string, byte[]>("RENAME", HardeningDecodeCompoundFuzz.EncodeOperation(OpRename, w =>
                    {
                        w.WriteVariableOpaque(Encoding.ASCII.GetBytes("hello.txt"));
                        w.WriteVariableOpaque(name);
                    })),
                };

                foreach (KeyValuePair<string, byte[]> item in cases)
                {
                    if (session.MinorVersion == 2U && item.Key != "LOOKUP")
                    {
                        // The NFSv4.2 listener implements only the operations RFC 7862 adds plus the session and
                        // filehandle operations; REMOVE, CREATE, and RENAME are NFS4ERR_NOTSUPP there.
                        continue;
                    }

                    List<byte[]> operations = session.Prefix();
                    operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                    if (item.Key == "RENAME")
                    {
                        operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(OpSaveFh, w => { }));
                    }

                    operations.Add(item.Value);
                    string context = session.Name + " " + item.Key + " of a name that is not UTF-8";
                    HardeningDecodeCompoundReply reply = await session.SendAsync(operations, context, token).ConfigureAwait(false);
                    int status = reply.Statuses[reply.Statuses.Count - 1];
                    if (reply.Opcodes[reply.Opcodes.Count - 1] != BitConverterOpcode(item.Value) || (status != Inval && status != BadChar))
                    {
                        throw new InvalidOperationException(
                            context + " must be NFS4ERR_INVAL or NFS4ERR_BADCHAR (RFC 7530 Section 12.7, RFC 8881 Section 14.5), got op "
                            + reply.Opcodes[reply.Opcodes.Count - 1] + " status " + status + ".");
                    }
                }
            });
        }

        internal static Task UndeclaredEnumValueIsBadXdrAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                List<KeyValuePair<string, byte[]>> cases = new List<KeyValuePair<string, byte[]>>
                {
                    new KeyValuePair<string, byte[]>("CREATE with nfs_ftype4 99", HardeningDecodeCompoundFuzz.EncodeOperation(OpCreate, w =>
                    {
                        w.WriteInt32(99);
                        w.WriteVariableOpaque(Encoding.ASCII.GetBytes("n"));
                        w.WriteUInt32(0U);
                        w.WriteUInt32(0U);
                    })),
                    new KeyValuePair<string, byte[]>("WRITE with stable_how4 7", HardeningDecodeCompoundFuzz.EncodeOperation(OpWrite, w =>
                    {
                        w.WriteUInt32(0U);
                        w.WriteFixedOpaque(new byte[12]);
                        w.WriteUInt64(0UL);
                        w.WriteInt32(7);
                        w.WriteVariableOpaque(new byte[] { 1, 2, 3 });
                    })),
                    new KeyValuePair<string, byte[]>("LOCK with nfs_lock_type4 9", HardeningDecodeCompoundFuzz.EncodeOperation(OpLock, w =>
                    {
                        w.WriteInt32(9);
                        w.WriteBoolean(false);
                        w.WriteUInt64(0UL);
                        w.WriteUInt64(1UL);
                        w.WriteBoolean(false);
                        w.WriteUInt32(0U);
                        w.WriteFixedOpaque(new byte[12]);
                        w.WriteUInt32(0U);
                    })),
                    new KeyValuePair<string, byte[]>("OPEN with opentype4 5", HardeningDecodeCompoundFuzz.EncodeOperation(OpOpen, w =>
                    {
                        w.WriteUInt32(0U);
                        w.WriteUInt32(1U);
                        w.WriteUInt32(0U);
                        w.WriteUInt64(1UL);
                        w.WriteVariableOpaque(Encoding.ASCII.GetBytes("owner"));
                        w.WriteInt32(5);
                        w.WriteInt32(0);
                        w.WriteVariableOpaque(Encoding.ASCII.GetBytes("hello.txt"));
                    })),
                };

                foreach (KeyValuePair<string, byte[]> item in cases)
                {
                    if (session.MinorVersion == 2U && !item.Key.StartsWith("WRITE", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    List<byte[]> operations = session.Prefix();
                    operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                    operations.Add(item.Value);
                    string context = session.Name + " " + item.Key;
                    HardeningDecodeCompoundReply reply = await session.SendAsync(operations, context, token).ConfigureAwait(false);
                    ExpectStatuses(reply, session.Successes(1, HardeningDecodeCompoundFuzz.BadXdr), context + " (RFC 7530 Section 13.1.1.1, RFC 8881 Section 15.1.1.1)");
                    ExpectOpcode(reply, reply.Opcodes.Count - 1, BitConverterOpcode(item.Value), context);
                }
            });
        }

        internal static Task TrailingBytesAndBadHeaderAreGarbageArgsAsync(CancellationToken cancellationToken)
        {
            return ForEachMinorVersionAsync(cancellationToken, async (session, harness, token) =>
            {
                List<byte[]> operations = session.Prefix();
                operations.Add(HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, w => { }));
                byte[] valid = HardeningDecodeCompoundFuzz.EncodeCompound(Encoding.ASCII.GetBytes("t"), session.MinorVersion, (uint)operations.Count, operations);
                byte[] trailing = new byte[valid.Length + 8];
                valid.CopyTo(trailing, 0);
                await session.ExpectGarbageAsync(trailing, session.Name + " eight bytes after the last operation", token).ConfigureAwait(false);

                // A tag length larger than the payload, and a payload too short to hold the header.
                await session.ExpectGarbageAsync(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0 }, session.Name + " tag length 0x7FFFFFFF", token).ConfigureAwait(false);
                await session.ExpectGarbageAsync(new byte[] { 0, 0, 0, 0, 0, 0, 0 }, session.Name + " seven-byte payload", token).ConfigureAwait(false);
                await session.ExpectGarbageAsync(Array.Empty<byte>(), session.Name + " empty payload", token).ConfigureAwait(false);
            });
        }

        private static uint BitConverterOpcode(byte[] operation)
        {
            return new XdrReader(operation).ReadUInt32();
        }

        private static void ExpectStatuses(HardeningDecodeCompoundReply reply, IReadOnlyList<int> expected, string context)
        {
            bool same = reply.Statuses.Count == expected.Count;
            for (int index = 0; same && index < expected.Count; index++)
            {
                same = reply.Statuses[index] == expected[index];
            }

            int last = expected.Count == 0 ? 0 : expected[expected.Count - 1];
            if (!same || reply.Status != last)
            {
                throw new InvalidOperationException(
                    context + ": expected statuses [" + string.Join(",", expected) + "] and COMPOUND status " + last + ", got ["
                    + string.Join(",", reply.Statuses) + "] and " + reply.Status + " (ops " + string.Join(",", reply.Opcodes) + ").");
            }
        }

        private static void ExpectOpcode(HardeningDecodeCompoundReply reply, int index, uint opcode, string context)
        {
            if (index < 0 || index >= reply.Opcodes.Count || reply.Opcodes[index] != opcode)
            {
                throw new InvalidOperationException(context + ": expected result " + index + " to be op " + opcode + ", got ops " + string.Join(",", reply.Opcodes) + ".");
            }
        }

        internal static Task FuzzV40OnLocalFileSystemAsync(CancellationToken cancellationToken)
        {
            return FuzzAsync(0U, true, cancellationToken);
        }

        internal static Task FuzzV41OnLocalFileSystemAsync(CancellationToken cancellationToken)
        {
            return FuzzAsync(1U, true, cancellationToken);
        }

        private static Task FuzzAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            return FuzzAsync(minorVersion, false, cancellationToken);
        }

        private static async Task FuzzAsync(uint minorVersion, bool localFileSystem, CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(localFileSystem, cancellationToken).ConfigureAwait(false);
            HardeningDecodeCompoundFuzz fuzz = new HardeningDecodeCompoundFuzz(harness, minorVersion, HardeningDecodeCompoundSession.CreateDispatch(harness, minorVersion));
            await fuzz.RunAsync("nfs4." + minorVersion + (localFileSystem ? "-local" : string.Empty), cancellationToken).ConfigureAwait(false);
        }

        private static async Task ForEachMinorVersionAsync(
            CancellationToken cancellationToken,
            Func<HardeningDecodeCompoundSession, HardeningDecodeHarness, CancellationToken, Task> body)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            for (uint minorVersion = 0U; minorVersion <= 2U; minorVersion++)
            {
                HardeningDecodeCompoundSession session = await HardeningDecodeCompoundSession.CreateAsync(harness, minorVersion, cancellationToken).ConfigureAwait(false);
                await body(session, harness, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
