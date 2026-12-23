namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decode-hardening cases for the single-argument RPC programs: NFSv3 (RFC 1813), MOUNT v3 (RFC 1813 Appendix I), NLM v4
    /// and NSM (XNFS), portmapper v2 (RFC 1833 Section 3) and rpcbind v3 and v4 (RFC 1833 Section 2).
    /// </summary>
    internal static class HardeningDecodeProgramCases
    {
        internal const uint NfsProgram = 100003U;
        internal const uint MountProgram = 100005U;
        internal const uint NlmProgram = 100021U;
        internal const uint NsmProgram = 100024U;
        internal const uint PortmapProgram = 100000U;

        private const int Nfs3ErrBadHandle = 10001;
        private const int Nfs3ErrStale = 70;

        internal static Task FuzzNfsV3Async(CancellationToken cancellationToken)
        {
            return FuzzNfsV3Async(false, cancellationToken);
        }

        internal static Task FuzzNfsV3OnLocalFileSystemAsync(CancellationToken cancellationToken)
        {
            return FuzzNfsV3Async(true, cancellationToken);
        }

        private static async Task FuzzNfsV3Async(bool localFileSystem, CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(localFileSystem, cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("nfs3/nfs3.x");
            grammar.Override = (typeName, random, writer) =>
            {
                if (typeName == "nfs_fh3" && random.Next(10) < 7)
                {
                    writer.WriteVariableOpaque(random.Next(2) == 0 ? harness.RootHandle : harness.FileHandle);
                    return true;
                }

                if (typeName == "filename3" && random.Next(2) == 0)
                {
                    string[] names = new string[] { "hello.txt", "dir", "new.txt", ".", ".." };
                    writer.WriteString(names[random.Next(names.Length)]);
                    return true;
                }

                return false;
            };

            await HardeningDecodeProgramFuzz.RunAsync(
                localFileSystem ? "nfs3-local" : "nfs3",
                grammar,
                grammar.GetProcedures("NFS_PROGRAM", "NFS_V3"),
                (procedure, payload) => harness.CreateCall(NfsProgram, 3U, procedure, payload),
                harness.NfsV3,
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzMountV3Async(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("nfs3/mount3.x");
            grammar.Override = (typeName, random, writer) =>
            {
                if (typeName == "dirpath" && random.Next(2) == 0)
                {
                    writer.WriteString("/");
                    return true;
                }

                return false;
            };

            await HardeningDecodeProgramFuzz.RunAsync(
                "mount3",
                grammar,
                grammar.GetProcedures("MOUNT_PROGRAM", "MOUNT_V3"),
                (procedure, payload) => harness.CreateCall(MountProgram, 3U, procedure, payload),
                harness.Mount,
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzNlmV4Async(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("nfs3/nlm4.x");
            await HardeningDecodeProgramFuzz.RunAsync(
                "nlm4",
                grammar,
                grammar.GetProcedures("NLM_PROG", "NLM4_VERS"),
                (procedure, payload) => harness.CreateCall(NlmProgram, 4U, procedure, payload),
                harness.Nlm,
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzNsmAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("nfs3/nsm.x");
            await HardeningDecodeProgramFuzz.RunAsync(
                "nsm",
                grammar,
                grammar.GetProcedures("SM_PROG", "SM_VERS"),
                (procedure, payload) => harness.CreateCall(NsmProgram, 1U, procedure, payload),
                harness.Nsm,
                IsUnusableNsmName,
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzPortmapV2Async(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("rpc/pmap_prot.x");
            await HardeningDecodeProgramFuzz.RunAsync(
                "pmap2",
                grammar,
                grammar.GetProcedures("PMAP_PROG", "PMAP_VERS"),
                (procedure, payload) => harness.CreateCall(PortmapProgram, 2U, procedure, payload),
                (request, token) => Task.FromResult(harness.RpcBind.Dispatch(request)),
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzRpcbindAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            HardeningDecodeXdrGrammar grammar = HardeningDecodeXdrGrammar.Load("rpc/rpcb_prot.x");
            await HardeningDecodeProgramFuzz.RunAsync(
                "rpcb3",
                grammar,
                grammar.GetProcedures("RPCBPROG", "RPCBVERS"),
                (procedure, payload) => harness.CreateCall(PortmapProgram, 3U, procedure, payload),
                (request, token) => Task.FromResult(harness.RpcBind.Dispatch(request)),
                cancellationToken).ConfigureAwait(false);
            await HardeningDecodeProgramFuzz.RunAsync(
                "rpcb4",
                grammar,
                grammar.GetProcedures("RPCBPROG", "RPCBVERS4"),
                (procedure, payload) => harness.CreateCall(PortmapProgram, 4U, procedure, payload),
                (request, token) => Task.FromResult(harness.RpcBind.Dispatch(request)),
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task V3OversizedFileHandleIsGarbageArgsAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);

            // RFC 1813 Section 2.3.3: nfs_fh3 is opaque<NFS3_FHSIZE> with NFS3_FHSIZE 64, so a 65 to 128 byte handle is not a
            // valid encoding of GETATTR3args: GARBAGE_ARGS (RFC 5531 Section 9), as the Linux server answers.
            foreach (int length in new int[] { 65, 128, 129, 4096 })
            {
                XdrWriter writer = new XdrWriter();
                writer.WriteVariableOpaque(new byte[length]);
                RpcMessageEnvelope reply = await CallV3Async(harness, 1U, writer.ToArray(), "GETATTR with a " + length + "-byte handle", cancellationToken).ConfigureAwait(false);
                ExpectAccept(reply, accept_stat.GARBAGE_ARGS, "GETATTR with a " + length + "-byte handle");
            }

            // A handle within NFS3_FHSIZE that this server never issued fails its consistency checks: NFS3ERR_BADHANDLE.
            foreach (int length in new int[] { 0, 1, 7, 64 })
            {
                byte[] bogus = new byte[length];
                for (int index = 0; index < bogus.Length; index++)
                {
                    bogus[index] = (byte)(0xA5 ^ index);
                }

                XdrWriter writer = new XdrWriter();
                writer.WriteVariableOpaque(bogus);
                RpcMessageEnvelope reply = await CallV3Async(harness, 1U, writer.ToArray(), "GETATTR with a bogus " + length + "-byte handle", cancellationToken).ConfigureAwait(false);
                ExpectAccept(reply, accept_stat.SUCCESS, "GETATTR with a bogus " + length + "-byte handle");
                int status = new XdrReader(reply.ProcedurePayload).ReadInt32();
                if (status != Nfs3ErrBadHandle && status != Nfs3ErrStale)
                {
                    throw new InvalidOperationException("GETATTR with a bogus " + length + "-byte handle must be NFS3ERR_BADHANDLE or NFS3ERR_STALE (RFC 1813 Section 2.6), got " + status + ".");
                }
            }
        }

        internal static async Task V3MalformedArgumentsAreGarbageArgsAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(cancellationToken).ConfigureAwait(false);
            byte[] root = harness.RootHandle;

            // CREATE3args with createmode3 7: RFC 4506 Section 4.3 makes an undeclared enum value an invalid encoding.
            XdrWriter create = new XdrWriter();
            create.WriteVariableOpaque(root);
            create.WriteString("x");
            create.WriteInt32(7);
            await ExpectGarbageAsync(harness, 8U, create.ToArray(), "CREATE with createmode3 7", cancellationToken).ConfigureAwait(false);

            // MKNOD3args with ftype3 99, a discriminant that selects no arm of mknoddata3 (RFC 4506 Section 4.15).
            XdrWriter mknod = new XdrWriter();
            mknod.WriteVariableOpaque(root);
            mknod.WriteString("n");
            mknod.WriteInt32(99);
            await ExpectGarbageAsync(harness, 11U, mknod.ToArray(), "MKNOD with ftype3 99", cancellationToken).ConfigureAwait(false);

            // WRITE3args with stable_how 3.
            XdrWriter write = new XdrWriter();
            write.WriteVariableOpaque(harness.FileHandle);
            write.WriteUInt64(0UL);
            write.WriteUInt32(1U);
            write.WriteInt32(3);
            write.WriteVariableOpaque(new byte[] { 1 });
            await ExpectGarbageAsync(harness, 7U, write.ToArray(), "WRITE with stable_how 3", cancellationToken).ConfigureAwait(false);

            // A boolean that is neither 0 nor 1 (SETATTR3args guard.check).
            XdrWriter setattr = new XdrWriter();
            setattr.WriteVariableOpaque(harness.FileHandle);
            for (int index = 0; index < 6; index++)
            {
                setattr.WriteUInt32(0U);
            }

            setattr.WriteUInt32(2U);
            await ExpectGarbageAsync(harness, 2U, setattr.ToArray(), "SETATTR with guard.check 2", cancellationToken).ConfigureAwait(false);

            // LOOKUP3args with a name length larger than the payload, a truncated payload, and trailing bytes.
            XdrWriter lookup = new XdrWriter();
            lookup.WriteVariableOpaque(root);
            lookup.WriteUInt32(0xFFFFFFF0U);
            await ExpectGarbageAsync(harness, 3U, lookup.ToArray(), "LOOKUP with a name length of 0xFFFFFFF0", cancellationToken).ConfigureAwait(false);

            XdrWriter good = new XdrWriter();
            good.WriteVariableOpaque(root);
            good.WriteString("hello.txt");
            byte[] valid = good.ToArray();
            await ExpectGarbageAsync(harness, 3U, valid.AsMemory(0, valid.Length - 4).ToArray(), "LOOKUP truncated by four bytes", cancellationToken).ConfigureAwait(false);
            byte[] trailing = new byte[valid.Length + 4];
            valid.CopyTo(trailing, 0);
            await ExpectGarbageAsync(harness, 3U, trailing, "LOOKUP with four trailing bytes", cancellationToken).ConfigureAwait(false);

            // READDIRPLUS3args is fixed size; an empty payload for any procedure but NULL is GARBAGE_ARGS.
            await ExpectGarbageAsync(harness, 17U, Array.Empty<byte>(), "READDIRPLUS with no arguments", cancellationToken).ConfigureAwait(false);
            await ExpectGarbageAsync(harness, 0U, new byte[] { 0, 0, 0, 1 }, "NULL with an argument", cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// NSM rejects an empty or blank host name with GARBAGE_ARGS: the XNFS SM protocol has no status for it and the
        /// name is unusable as a monitor key, so that reply to a well-formed encoding is accepted.
        /// </summary>
        private static bool IsUnusableNsmName(HardeningDecodeProcedure procedure, byte[] payload)
        {
            try
            {
                XdrReader reader = new XdrReader(payload);
                switch (procedure.Name)
                {
                    case "SM_STAT":
                        return string.IsNullOrWhiteSpace(sm_name.ReadFrom(reader).mon_name);
                    case "SM_MON":
                        mon monitor = mon.ReadFrom(reader);
                        return string.IsNullOrWhiteSpace(monitor.mon_id?.mon_name) || string.IsNullOrWhiteSpace(monitor.mon_id?.my_id?.my_name);
                    case "SM_UNMON":
                        mon_id identity = mon_id.ReadFrom(reader);
                        return string.IsNullOrWhiteSpace(identity.mon_name) || string.IsNullOrWhiteSpace(identity.my_id?.my_name);
                    case "SM_UNMON_ALL":
                        return string.IsNullOrWhiteSpace(my_id.ReadFrom(reader).my_name);
                    case "SM_NOTIFY":
                        return string.IsNullOrWhiteSpace(stat_chge.ReadFrom(reader).mon_name);
                    default:
                        return false;
                }
            }
            catch (XdrDataException)
            {
                return false;
            }
        }

        internal static async Task<RpcMessageEnvelope> CallV3Async(HardeningDecodeHarness harness, uint procedure, byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope request = harness.CreateCall(NfsProgram, 3U, procedure, payload);
            return await HardeningDecodeHarness.CallAsync(token => harness.NfsV3(request, token), context, cancellationToken).ConfigureAwait(false);
        }

        internal static void ExpectAccept(RpcMessageEnvelope reply, accept_stat expected, string context)
        {
            accept_stat? actual = HardeningDecodeHarness.GetAcceptStatus(reply);
            if (actual != expected)
            {
                throw new InvalidOperationException(context + ": expected MSG_ACCEPTED " + expected + ", got " + HardeningDecodeHarness.Describe(reply) + ".");
            }
        }

        private static async Task ExpectGarbageAsync(HardeningDecodeHarness harness, uint procedure, byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await CallV3Async(harness, procedure, payload, context, cancellationToken).ConfigureAwait(false);
            ExpectAccept(reply, accept_stat.GARBAGE_ARGS, context + " (RFC 5531 Section 9)");
        }
    }
}
