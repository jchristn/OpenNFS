namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV40SuiteSupport;

    /// <summary>
    /// NFSv4.0 cases for a file removed while open (RFC 7530 16.25, 4.2.3): LOOKUPP from its filehandle, and an OPEN of
    /// the file interleaved with a REMOVE of it by another client. Either the OPEN is ordered first and the REMOVE keeps
    /// the file until the last CLOSE, or the REMOVE is ordered first and the OPEN gets NFS4ERR_NOENT.
    /// </summary>
    internal static class Nfs40RemovedOpenFileComplianceCases
    {
        private const string WindowsSkipReason = "LocalNfsFileSystem keeps removed open files only on Linux and macOS.";
        private const string Owner = "race-owner-40";
        private const uint ReadCount = 4096U;
        private static readonly TimeSpan _PauseTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan _BlockedWindow = TimeSpan.FromMilliseconds(500);
        private static int _NextXid = 0x74000000;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            string? skipReason = OperatingSystem.IsWindows() ? WindowsSkipReason : null;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(
                    ComplianceProtocol.NfsV40,
                    "LookupParentFromRemovedOpenFileIsNotDir",
                    "RFC 7530 16.14.4, 16.25, 4.2.3: LOOKUPP with the filehandle of a regular file removed while open is NFS4ERR_NOTDIR (the handle is not stale), and PUTFH of it is NFS4ERR_STALE after the last CLOSE",
                    new[] { "LOOKUPP", "REMOVE", "PUTFH" },
                    LookupParentFromRemovedOpenFileAsync,
                    errors: new[] { "LOOKUPP:NFS4ERR_NOTDIR", "PUTFH:NFS4ERR_STALE" },
                    skipReason: skipReason),
                ComplianceCases.Server(
                    ComplianceProtocol.NfsV40,
                    "OpenOrderedBeforeConcurrentRemoveKeepsFile",
                    "RFC 7530 16.16, 16.25: a REMOVE by another client that arrives while an OPEN of the same file is between its lookup and its state waits for the OPEN, then keeps the file: READ through the open stateid succeeds until CLOSE",
                    new[] { "OPEN", "REMOVE" },
                    OpenBeforeRemoveAsync,
                    skipReason: skipReason),
                ComplianceCases.Server(
                    ComplianceProtocol.NfsV40,
                    "RemoveOrderedBeforeConcurrentOpenGivesNoent",
                    "RFC 7530 16.16.5, 16.25: an OPEN by another client that arrives while a REMOVE of the same file is removing it gets NFS4ERR_NOENT, never an open of the removed file",
                    new[] { "OPEN", "REMOVE" },
                    RemoveBeforeOpenAsync,
                    errors: new[] { "OPEN:NFS4ERR_NOENT" },
                    skipReason: skipReason),
            };
        }

        private static async Task LookupParentFromRemovedOpenFileAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer());
            ulong clientId = await CreateClientAsync(service, "removed-open-lookupp-40", cancellationToken).ConfigureAwait(false);
            COMPOUND4res open = await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), OpenFile(clientId), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            Expect(open.status == nfsstat4.NFS4_OK, "OPEN must succeed, got " + open.status + ".");
            Nfs40OpenedFile opened = await ConfirmAsync(service, open, cancellationToken).ConfigureAwait(false);

            ExpectFinal(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from the open file before REMOVE");
            ExpectFinal(await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Remove()).ConfigureAwait(false), nfsstat4.NFS4_OK, "REMOVE of the open file");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The removed open file must be kept.");

            COMPOUND4res lookupParent = await SendAsync(service, cancellationToken, PutFh(opened.Handle), Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false);
            Expect(lookupParent.resarray!.Length == 2 && lookupParent.resarray[0].opputfh!.status == nfsstat4.NFS4_OK, "PUTFH of the removed open file must succeed.");
            ExpectFinal(lookupParent, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from the removed open file (RFC 7530 16.14.4: the current filehandle is not a directory)");

            ExpectFinal(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Close(opened)).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLOSE of the removed open file");
            ExpectFinal(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE, "PUTFH of the removed file after its last CLOSE");
        }

        private static async Task OpenBeforeRemoveAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer());
            ulong clientId = await CreateClientAsync(service, "race-opener-40", cancellationToken).ConfigureAwait(false);

            HostCallPause pause = fixture.FileSystem.PauseLookup(fixture.FilePath);
            Task<COMPOUND4res> openTask = Task.Run(() => SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), OpenFile(clientId), Simple(nfs_opnum4.OP_GETFH)), cancellationToken);
            await pause.Reached.WaitAsync(_PauseTimeout, cancellationToken).ConfigureAwait(false);
            Task<COMPOUND4res> removeTask = Task.Run(() => SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Remove()), cancellationToken);
            Task first = await Task.WhenAny(removeTask, Task.Delay(_BlockedWindow, cancellationToken)).ConfigureAwait(false);
            bool removeFinishedFirst = first == removeTask;
            pause.Resume();

            COMPOUND4res open = await openTask.ConfigureAwait(false);
            COMPOUND4res remove = await removeTask.ConfigureAwait(false);
            Expect(!removeFinishedFirst, "The REMOVE must wait for the OPEN that resolved the name before it.");
            ExpectFinal(open, nfsstat4.NFS4_OK, "OPEN ordered before the REMOVE");
            ExpectFinal(remove, nfsstat4.NFS4_OK, "REMOVE ordered after the OPEN");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The REMOVE must keep the file the OPEN holds.");

            Nfs40OpenedFile opened = await ConfirmAsync(service, open, cancellationToken).ConfigureAwait(false);
            COMPOUND4res read = await SendAsync(service, cancellationToken, PutFh(opened.Handle), Read(opened.StateId)).ConfigureAwait(false);
            ExpectFinal(read, nfsstat4.NFS4_OK, "READ through the open of the removed file");
            Expect(Encoding.UTF8.GetString(read.resarray![1].opread!.resok4!.data!) == RemovedOpenFileRaceFixture.Content, "READ must return the removed file's content.");
            ExpectFinal(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Close(opened)).ConfigureAwait(false), nfsstat4.NFS4_OK, "CLOSE of the removed file");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "The kept file must be released after its last CLOSE.");
        }

        private static async Task RemoveBeforeOpenAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer());
            ulong clientId = await CreateClientAsync(service, "race-late-opener-40", cancellationToken).ConfigureAwait(false);

            HostCallPause pause = fixture.FileSystem.PauseDelete(fixture.FilePath);
            Task<COMPOUND4res> removeTask = Task.Run(() => SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Remove()), cancellationToken);
            await pause.Reached.WaitAsync(_PauseTimeout, cancellationToken).ConfigureAwait(false);
            Task<COMPOUND4res> openTask = Task.Run(() => SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), OpenFile(clientId), Simple(nfs_opnum4.OP_GETFH)), cancellationToken);
            _ = await Task.WhenAny(openTask, Task.Delay(_BlockedWindow, cancellationToken)).ConfigureAwait(false);
            pause.Resume();

            COMPOUND4res remove = await removeTask.ConfigureAwait(false);
            COMPOUND4res open = await openTask.ConfigureAwait(false);
            ExpectFinal(remove, nfsstat4.NFS4_OK, "REMOVE ordered before the OPEN");
            if (open.status == nfsstat4.NFS4_OK)
            {
                Nfs40OpenedFile opened = await ConfirmAsync(service, open, cancellationToken).ConfigureAwait(false);
                COMPOUND4res read = await SendAsync(service, cancellationToken, PutFh(opened.Handle), Read(opened.StateId)).ConfigureAwait(false);
                throw new InvalidOperationException(
                    "An OPEN racing a REMOVE succeeded on a file that was removed without being kept (kept files: "
                    + fixture.FileSystem.RetainedFileCount + ", READ through the open: " + read.status + ").");
            }

            ExpectFinal(open, nfsstat4.NFS4ERR_NOENT, "OPEN ordered after the REMOVE");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "No file may be kept when no open was granted.");
        }

        private static async Task<ulong> CreateClientAsync(Nfs40CompoundService service, string name, CancellationToken cancellationToken)
        {
            ClientSessionContext client = await CreateClientSessionAsync(
                service,
                name,
                Encoding.UTF8.GetBytes("verifier"),
                (uint)Interlocked.Add(ref _NextXid, 4),
                cancellationToken).ConfigureAwait(false);
            return client.ClientId;
        }

        private static async Task<Nfs40OpenedFile> ConfirmAsync(Nfs40CompoundService service, COMPOUND4res open, CancellationToken cancellationToken)
        {
            OPEN4resok result = open.resarray![1].opopen!.resok4!;
            byte[] handle = open.resarray![2].opgetfh!.resok4!.@object!.Value!;
            stateid4 stateId = result.stateid!;
            uint nextSequence = 2U;
            if ((result.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0)
            {
                COMPOUND4res confirm = await SendAsync(
                    service,
                    cancellationToken,
                    PutFh(handle),
                    new nfs_argop4
                    {
                        argop = nfs_opnum4.OP_OPEN_CONFIRM,
                        opopen_confirm = new OPEN_CONFIRM4args { open_stateid = stateId, seqid = CreateSequenceId(nextSequence) },
                    }).ConfigureAwait(false);
                ExpectFinal(confirm, nfsstat4.NFS4_OK, "OPEN_CONFIRM");
                stateId = confirm.resarray![1].opopen_confirm!.resok4!.open_stateid!;
                nextSequence++;
            }

            return new Nfs40OpenedFile(handle, stateId, nextSequence, result);
        }

        private static async Task<COMPOUND4res> SendAsync(Nfs40CompoundService service, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return ReadCompoundReply(
                await service.DispatchAsync(
                    CreateCompoundCall((uint)Interlocked.Increment(ref _NextXid), "removed-open-file", 0U, operations),
                    cancellationToken).ConfigureAwait(false));
        }

        private static nfs_argop4 OpenFile(ulong clientId)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_OPEN,
                opopen = CreateOpenExistingArguments(
                    clientId,
                    Owner,
                    1U,
                    (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_BOTH,
                    (uint)Nfs40Constants.OPEN4_SHARE_DENY_NONE,
                    RemovedOpenFileRaceFixture.FileName),
            };
        }

        private static nfs_argop4 Close(Nfs40OpenedFile opened)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CLOSE,
                opclose = new CLOSE4args { seqid = CreateSequenceId(opened.NextSeqid), open_stateid = opened.StateId },
            };
        }

        private static nfs_argop4 Read(stateid4 stateId)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_READ,
                opread = new READ4args { stateid = stateId, offset = new offset4 { Value = 0UL }, count = new count4 { Value = ReadCount } },
            };
        }

        private static nfs_argop4 Remove()
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_REMOVE, opremove = new REMOVE4args { target = CreatePathComponent(RemovedOpenFileRaceFixture.FileName) } };
        }

        private static nfs_argop4 Simple(nfs_opnum4 operation)
        {
            return new nfs_argop4 { argop = operation };
        }

        private static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        private static void ExpectFinal(COMPOUND4res result, nfsstat4 expected, string what)
        {
            Expect(result.status == expected, what + ": expected " + expected + ", got " + result.status + ".");
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
