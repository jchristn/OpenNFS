namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal.V42;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;
    using V40 = OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// NFSv4.2 operations that read or write file data during a grace period (RFC 8881 section 8.4.2, which NFSv4.2
    /// keeps, RFC 7862 section 1): READ_PLUS, ALLOCATE, DEALLOCATE, COPY, and CLONE get NFS4ERR_GRACE only where a
    /// reclaimable record of another client could conflict, and are served otherwise.
    /// </summary>
    internal static class ClusterStateV42GraceIoCases
    {
        private const string SuiteId = "ClusterStateSuites";
        private const string CopySourcePath = @"C:\exports\docs\copy.txt";
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const uint MinorVersion = 2U;
        private const uint CallbackProgram = 0x40000000U;
        private const uint ChannelMaximumBytes = 65536U;
        private const uint ChannelMaximumOperations = 16U;
        private static int _NextXid = 4200;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("Nfs42GraceIoRefusedOnlyWhereReclaimableLockOverlaps", "RFC 8881 8.4.2 in NFSv4.2: during grace READ_PLUS, ALLOCATE, DEALLOCATE, COPY (source and destination), and CLONE get NFS4ERR_GRACE only where a reclaimable lock overlaps, and all are served once grace ends", RefusedWhereLockOverlapsAsync),
                Create("Nfs42GraceIoLeavesUnsupportedOperationsNotSupported", "RFC 7862 15.2, 15.13: COPY and CLONE on a host without copy support stay NFS4ERR_NOTSUPP during grace", UnsupportedStaysNotSupportedAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> executeAsync)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: executeAsync);
        }

        private static stateid4 Anonymous => new stateid4 { seqid = 0U, other = new byte[12] };

        private static async Task<NfsStateSettings> FailHolderAsync(InMemoryNfsStateStore store, string holderInstance, CancellationToken cancellationToken)
        {
            ClusterStateNode holderNode = await CreateNodeAsync(store, holderInstance, cancellationToken).ConfigureAwait(false);
            ClusterStateV40Client holder = new ClusterStateV40Client(holderNode, holderInstance + "-client", new byte[] { 42, 42, 42, 42, 42, 42, 42, 42 });
            await holder.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ClusterStateOpenOutcome open = await holder.OpenAsync("h", AccessBoth, DenyNone, cancellationToken).ConfigureAwait(false);
            Expect(open.Status == V40.nfsstat4.NFS4_OK, "Holder OPEN should succeed, got " + open.Status + ".");
            ClusterStateLockOutcome locked = await holder.LockAsync("h", open.StateId!, "hl", V40.nfs_lock_type4.WRITE_LT, 100UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(locked.Status == V40.nfsstat4.NFS4_OK, "Holder LOCK of bytes 100-109 should be granted, got " + locked.Status + ".");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            _ = await coordinator.ReportInstanceFailedAsync(holderInstance, cancellationToken: cancellationToken).ConfigureAwait(false);
            return holderNode.StateSettings;
        }

        private static async Task<Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>>> StartV42Async(INfsStateStore store, RecordingNfsCopyClone? copyClone, CancellationToken cancellationToken)
        {
            CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, OpenNFS.Server.NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\exports"] = OpenNFS.Server.NfsPathKind.Directory,
                    [@"C:\exports\docs"] = OpenNFS.Server.NfsPathKind.Directory,
                    [NotesSourcePath] = OpenNFS.Server.NfsPathKind.File,
                    [CopySourcePath] = OpenNFS.Server.NfsPathKind.File,
                });
            await fileSystem.WriteFileAsync(new NfsWriteFileRequest(NotesSourcePath, 0UL, new byte[256], NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
            await fileSystem.WriteFileAsync(new NfsWriteFileRequest(CopySourcePath, 0UL, Encoding.ASCII.GetBytes("copy-source"), NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", @"C:\exports")
                .UseStateSettings(new NfsStateSettings { Store = store, InstanceId = "grace42-server" });
            if (copyClone is not null)
            {
                builder.UseCopyClone(copyClone);
            }

            OpenNfsServer server = builder.Build();
            Nfs41SessionOperationProcessor sessions = NfsV41SuiteSupport.CreateProcessorWithScope("grace42");
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler = OpenNfsTcpNfs42ServerHost.CreateRequestHandler(server, sessions);
            Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> raw = async (arguments, token) =>
            {
                XdrWriter writer = new XdrWriter();
                arguments.WriteTo(writer);
                RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                    xid: (uint)Interlocked.Increment(ref _NextXid),
                    program: (uint)NFS4_PROGRAM_Program.Program,
                    version: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                    procedure: (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND,
                    credential: RpcAuthenticationCodec.CreateNone(),
                    verifier: RpcAuthenticationCodec.CreateNone(),
                    procedurePayload: writer.ToArray());
                RpcMessageEnvelope reply = await handler(request, "127.0.0.1:4242", token).ConfigureAwait(false);
                Expect(reply.Header.body?.rbody?.areply?.reply_data?.stat == accept_stat.SUCCESS, "The NFSv4.2 COMPOUND should be accepted.");
                XdrReader reader = new XdrReader(reply.ProcedurePayload.ToArray());
                COMPOUND4res result = COMPOUND4res.ReadFrom(reader);
                reader.EnsureFullyConsumed();
                return result;
            };

            // RFC 8881 18.46.3: every COMPOUND after the session is created starts with SEQUENCE.
            COMPOUND4res exchanged = await raw(Compound(new nfs_argop4
            {
                argop = nfs_opnum4.OP_EXCHANGE_ID,
                opexchange_id = new EXCHANGE_ID4args
                {
                    eia_clientowner = new client_owner4 { co_verifier = new verifier4 { Value = new byte[8] }, co_ownerid = Encoding.UTF8.GetBytes("grace42-client") },
                    eia_flags = 0U,
                    eia_state_protect = new state_protect4_a { spa_how = state_protect_how4.SP4_NONE },
                    eia_client_impl_id = Array.Empty<nfs_impl_id4>(),
                },
            }), cancellationToken).ConfigureAwait(false);
            EXCHANGE_ID4resok exchange = exchanged.resarray![0].opexchange_id!.eir_resok4!;
            COMPOUND4res created = await raw(Compound(new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE_SESSION,
                opcreate_session = new CREATE_SESSION4args
                {
                    csa_clientid = exchange.eir_clientid,
                    csa_sequence = exchange.eir_sequenceid,
                    csa_flags = 0U,
                    csa_fore_chan_attrs = Channel(),
                    csa_back_chan_attrs = Channel(),
                    csa_cb_program = CallbackProgram,
                    csa_sec_parms = new[] { new callback_sec_parms4 { cb_secflavor = 0 } },
                },
            }), cancellationToken).ConfigureAwait(false);
            byte[] sessionId = created.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;
            uint sequence = 0U;
            return (arguments, token) =>
            {
                sequence++;
                List<nfs_argop4> operations = new List<nfs_argop4>
                {
                    new nfs_argop4
                    {
                        argop = nfs_opnum4.OP_SEQUENCE,
                        opsequence = new SEQUENCE4args
                        {
                            sa_sessionid = new sessionid4 { Value = sessionId },
                            sa_sequenceid = new sequenceid4 { Value = sequence },
                            sa_slotid = new slotid4 { Value = 0U },
                            sa_highest_slotid = new slotid4 { Value = 0U },
                            sa_cachethis = false,
                        },
                    },
                };
                operations.AddRange(arguments.argarray!);
                arguments.argarray = operations.ToArray();
                return raw(arguments, token);
            };
        }

        private static COMPOUND4args Compound(params nfs_argop4[] operations)
        {
            return new COMPOUND4args { tag = new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } }, minorversion = MinorVersion, argarray = operations };
        }

        private static channel_attrs4 Channel()
        {
            return new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = 0U },
                ca_maxrequestsize = new count4 { Value = ChannelMaximumBytes },
                ca_maxresponsesize = new count4 { Value = ChannelMaximumBytes },
                ca_maxresponsesize_cached = new count4 { Value = ChannelMaximumBytes },
                ca_maxoperations = new count4 { Value = ChannelMaximumOperations },
                ca_maxrequests = new count4 { Value = 1U },
                ca_rdma_ird = Array.Empty<uint>(),
            };
        }

        private static nfs_argop4[] PutFile(string name)
        {
            return new[]
            {
                new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH },
                new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component("docs") } },
                new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component(name) } },
            };
        }

        private static async Task<nfsstat4> RunAsync(Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> send, IReadOnlyList<nfs_argop4> operations, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await send(Compound(new List<nfs_argop4>(operations).ToArray()), cancellationToken).ConfigureAwait(false);
            return result.status ?? nfsstat4.NFS4ERR_SERVERFAULT;
        }

        private static Task<nfsstat4> OnNotesAsync(Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> send, nfs_argop4 operation, CancellationToken cancellationToken)
        {
            List<nfs_argop4> operations = new List<nfs_argop4>(PutFile("notes.txt")) { operation };
            return RunAsync(send, operations, cancellationToken);
        }

        private static Task<nfsstat4> BetweenAsync(Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> send, string source, string destination, nfs_argop4 operation, CancellationToken cancellationToken)
        {
            List<nfs_argop4> operations = new List<nfs_argop4>(PutFile(source)) { new nfs_argop4 { argop = nfs_opnum4.OP_SAVEFH } };
            operations.AddRange(PutFile(destination));
            operations.Add(operation);
            return RunAsync(send, operations, cancellationToken);
        }

        private static component4 Component(string name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }

        private static nfs_argop4 ReadPlus(ulong offset, uint count)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_READ_PLUS, opread_plus = new READ_PLUS4args { rpa_stateid = Anonymous, rpa_offset = new offset4 { Value = offset }, rpa_count = new count4 { Value = count } } };
        }

        private static nfs_argop4 Allocate(ulong offset, ulong length)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_ALLOCATE, opallocate = new ALLOCATE4args { aa_stateid = Anonymous, aa_offset = new offset4 { Value = offset }, aa_length = new length4 { Value = length } } };
        }

        private static nfs_argop4 Deallocate(ulong offset, ulong length)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DEALLOCATE, opdeallocate = new DEALLOCATE4args { da_stateid = Anonymous, da_offset = new offset4 { Value = offset }, da_length = new length4 { Value = length } } };
        }

        private static nfs_argop4 Copy(ulong sourceOffset, ulong destinationOffset, ulong count)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_COPY,
                opcopy = new COPY4args
                {
                    ca_src_stateid = Anonymous,
                    ca_dst_stateid = Anonymous,
                    ca_src_offset = new offset4 { Value = sourceOffset },
                    ca_dst_offset = new offset4 { Value = destinationOffset },
                    ca_count = new length4 { Value = count },
                    ca_consecutive = true,
                    ca_synchronous = true,
                    ca_source_server = Array.Empty<netloc4>(),
                },
            };
        }

        private static nfs_argop4 Clone(ulong sourceOffset, ulong destinationOffset, ulong count)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CLONE,
                opclone = new CLONE4args
                {
                    cl_src_stateid = Anonymous,
                    cl_dst_stateid = Anonymous,
                    cl_src_offset = new offset4 { Value = sourceOffset },
                    cl_dst_offset = new offset4 { Value = destinationOffset },
                    cl_count = new length4 { Value = count },
                },
            };
        }

        private static void ExpectStatus(nfsstat4 actual, nfsstat4 expected, string what)
        {
            Expect(actual == expected, what + ": expected " + expected + ", got " + actual + ".");
        }

        private static async Task RefusedWhereLockOverlapsAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            RecordingNfsCopyClone copyClone = new RecordingNfsCopyClone();
            Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> send = await StartV42Async(store, copyClone, cancellationToken).ConfigureAwait(false);
            ExpectStatus(await OnNotesAsync(send, ReadPlus(104UL, 2U), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ_PLUS before grace");

            _ = await FailHolderAsync(store, "grace42-holder", cancellationToken).ConfigureAwait(false);

            ExpectStatus(await OnNotesAsync(send, ReadPlus(104UL, 2U), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ_PLUS inside the reclaimable lock");
            ExpectStatus(await OnNotesAsync(send, ReadPlus(0UL, 100U), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ_PLUS before the lock");
            ExpectStatus(await OnNotesAsync(send, Allocate(109UL, 1UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "ALLOCATE of the last locked byte");
            ExpectStatus(await OnNotesAsync(send, Allocate(200UL, 10UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "ALLOCATE after the lock");
            ExpectStatus(await OnNotesAsync(send, Deallocate(95UL, 6UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "DEALLOCATE reaching the first locked byte");
            ExpectStatus(await OnNotesAsync(send, Deallocate(0UL, 50UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "DEALLOCATE before the lock");

            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Copy(100UL, 0UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "COPY reading from the reclaimable lock");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Copy(0UL, 0UL, 0UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "COPY of the whole source (count 0) across the lock");
            ExpectStatus(await BetweenAsync(send, "copy.txt", "notes.txt", Copy(0UL, 105UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "COPY writing into the reclaimable lock");
            ExpectStatus(await BetweenAsync(send, "copy.txt", "notes.txt", Copy(0UL, 300UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "COPY writing after the lock");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Copy(0UL, 0UL, 10UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "COPY reading before the lock");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Clone(96UL, 0UL, 8UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "CLONE from the reclaimable lock");
            ExpectStatus(await BetweenAsync(send, "copy.txt", "notes.txt", Clone(0UL, 0UL, 0UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "CLONE into the file from offset 0 to the end");
            ExpectStatus(await BetweenAsync(send, "copy.txt", "notes.txt", Clone(0UL, 0UL, 8UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLONE before the lock");
            Expect(copyClone.CopyCount == 2 && copyClone.CloneCount == 1, "Only the served COPY and CLONE requests may reach the host, saw " + copyClone.CopyCount + " and " + copyClone.CloneCount + ".");

            NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
            Expect(await coordinator.EndGraceAsync(cancellationToken).ConfigureAwait(false), "Ending grace should succeed.");
            ExpectStatus(await OnNotesAsync(send, ReadPlus(104UL, 2U), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ_PLUS after grace");
            ExpectStatus(await OnNotesAsync(send, Allocate(109UL, 1UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "ALLOCATE after grace");
            ExpectStatus(await OnNotesAsync(send, Deallocate(95UL, 6UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "DEALLOCATE after grace");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Copy(100UL, 0UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "COPY after grace");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Clone(96UL, 0UL, 8UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLONE after grace");
        }

        private static async Task UnsupportedStaysNotSupportedAsync(CancellationToken cancellationToken)
        {
            InMemoryNfsStateStore store = new InMemoryNfsStateStore();
            Func<COMPOUND4args, CancellationToken, Task<COMPOUND4res>> send = await StartV42Async(store, null, cancellationToken).ConfigureAwait(false);
            _ = await FailHolderAsync(store, "grace42-unsupported", cancellationToken).ConfigureAwait(false);
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Copy(100UL, 0UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTSUPP, "COPY without a copy host during grace");
            ExpectStatus(await BetweenAsync(send, "notes.txt", "copy.txt", Clone(100UL, 0UL, 4UL), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTSUPP, "CLONE without a clone host during grace");
            ExpectStatus(await OnNotesAsync(send, ReadPlus(104UL, 2U), cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_GRACE, "READ_PLUS during grace on the same server");
        }
    }
}
