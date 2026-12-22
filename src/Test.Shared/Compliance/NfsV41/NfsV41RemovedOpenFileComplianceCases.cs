namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 cases for a file removed while open (RFC 8881 18.25, 4.2.3): LOOKUPP from its filehandle, and an OPEN of
    /// the file on one connection interleaved with a REMOVE of it on another. Either the OPEN is ordered first and the
    /// REMOVE keeps the file until the last CLOSE, or the REMOVE is ordered first and the OPEN gets NFS4ERR_NOENT; an
    /// OPEN never succeeds on a file that is then removed without being kept.
    /// </summary>
    internal static class NfsV41RemovedOpenFileComplianceCases
    {
        private const string WindowsSkipReason = "LocalNfsFileSystem keeps removed open files only on Linux and macOS.";
        private const int OpenIndex = 2;
        private const int HandleIndex = 3;
        private const uint ReadCount = 4096U;
        private static readonly TimeSpan _PauseTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan _BlockedWindow = TimeSpan.FromMilliseconds(500);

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
                    ComplianceProtocol.NfsV41,
                    "LookupParentFromRemovedOpenFileIsNotDir",
                    "RFC 8881 18.14.3, 18.25, 4.2.3: LOOKUPP with the filehandle of a regular file removed while open is NFS4ERR_NOTDIR (the handle is not stale), and PUTFH of it is NFS4ERR_STALE after the last CLOSE",
                    new[] { "LOOKUPP", "REMOVE", "PUTFH" },
                    LookupParentFromRemovedOpenFileAsync,
                    errors: new[] { "LOOKUPP:NFS4ERR_NOTDIR", "PUTFH:NFS4ERR_STALE" },
                    skipReason: skipReason),
                ComplianceCases.Server(
                    ComplianceProtocol.NfsV41,
                    "OpenOrderedBeforeConcurrentRemoveKeepsFile",
                    "RFC 8881 18.16, 18.25: a REMOVE on another connection that arrives while an OPEN of the same file is between its lookup and its state waits for the OPEN, then keeps the file: READ through the open stateid succeeds until CLOSE",
                    new[] { "OPEN", "REMOVE" },
                    OpenBeforeRemoveAsync,
                    skipReason: skipReason),
                ComplianceCases.Server(
                    ComplianceProtocol.NfsV41,
                    "RemoveOrderedBeforeConcurrentOpenGivesNoent",
                    "RFC 8881 18.16.3, 18.25: an OPEN on another connection that arrives while a REMOVE of the same file is removing it gets NFS4ERR_NOENT, never an open of the removed file",
                    new[] { "OPEN", "REMOVE" },
                    RemoveBeforeOpenAsync,
                    errors: new[] { "OPEN:NFS4ERR_NOENT" },
                    skipReason: skipReason),
            };
        }

        private static async Task LookupParentFromRemovedOpenFileAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer());
            await using Nfs41WireTestClient client = await ConnectAsync(server, "removed-open-lookupp", cancellationToken).ConfigureAwait(false);
            COMPOUND4res open = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), OpenFile(), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(open, nfsstat4.NFS4_OK, "OPEN");
            stateid4 stateId = open.resarray![OpenIndex].opopen!.resok4!.stateid!;
            byte[] handle = open.resarray![HandleIndex].opgetfh!.resok4!.@object!.Value!;

            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOTDIR,
                "LOOKUPP from the open file before REMOVE");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(RemovedOpenFileRaceFixture.FileName)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "REMOVE of the open file");
            Nfs41WireAssert.True(fixture.FileSystem.RetainedFileCount == 1, "The removed open file must be kept.");

            COMPOUND4res lookupParent = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false);
            Nfs41WireAssert.Status(lookupParent, 1, nfsstat4.NFS4_OK, "PUTFH of the removed open file");
            Nfs41WireAssert.Final(lookupParent, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from the removed open file (RFC 8881 18.14.3: the current filehandle is not a directory)");

            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(stateId)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "CLOSE of the removed open file");
            Nfs41WireAssert.Final(
                await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_STALE,
                "PUTFH of the removed file after its last CLOSE");
        }

        private static async Task OpenBeforeRemoveAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer());
            await using Nfs41WireTestClient opener = await ConnectAsync(server, "race-opener", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient remover = await ConnectAsync(server, "race-remover", cancellationToken).ConfigureAwait(false);

            HostCallPause pause = fixture.FileSystem.PauseLookup(fixture.FilePath);
            Task<COMPOUND4res> openTask = opener.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), OpenFile(), Nfs41WireOps.GetFh());
            await pause.Reached.WaitAsync(_PauseTimeout, cancellationToken).ConfigureAwait(false);
            Task<COMPOUND4res> removeTask = remover.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(RemovedOpenFileRaceFixture.FileName));
            Task first = await Task.WhenAny(removeTask, Task.Delay(_BlockedWindow, cancellationToken)).ConfigureAwait(false);
            bool removeFinishedFirst = first == removeTask;
            pause.Resume();

            COMPOUND4res open = await openTask.ConfigureAwait(false);
            COMPOUND4res remove = await removeTask.ConfigureAwait(false);
            Nfs41WireAssert.True(!removeFinishedFirst, "The REMOVE must wait for the OPEN that resolved the name before it.");
            Nfs41WireAssert.Final(open, nfsstat4.NFS4_OK, "OPEN ordered before the REMOVE");
            Nfs41WireAssert.Final(remove, nfsstat4.NFS4_OK, "REMOVE ordered after the OPEN");
            Nfs41WireAssert.True(fixture.FileSystem.RetainedFileCount == 1, "The REMOVE must keep the file the OPEN holds.");

            stateid4 stateId = open.resarray![OpenIndex].opopen!.resok4!.stateid!;
            byte[] handle = open.resarray![HandleIndex].opgetfh!.resok4!.@object!.Value!;
            COMPOUND4res read = await opener.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(stateId, 0UL, ReadCount)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ through the open of the removed file");
            Nfs41WireAssert.True(
                Encoding.UTF8.GetString(read.resarray![2].opread!.resok4!.data!) == RemovedOpenFileRaceFixture.Content,
                "READ must return the removed file's content.");
            Nfs41WireAssert.Final(
                await opener.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(stateId)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "CLOSE of the removed file");
            Nfs41WireAssert.True(fixture.FileSystem.RetainedFileCount == 0, "The kept file must be released after its last CLOSE.");
        }

        private static async Task RemoveBeforeOpenAsync(CancellationToken cancellationToken)
        {
            using RemovedOpenFileRaceFixture fixture = new RemovedOpenFileRaceFixture();
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer());
            await using Nfs41WireTestClient opener = await ConnectAsync(server, "race-late-opener", cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient remover = await ConnectAsync(server, "race-early-remover", cancellationToken).ConfigureAwait(false);

            HostCallPause pause = fixture.FileSystem.PauseDelete(fixture.FilePath);
            Task<COMPOUND4res> removeTask = remover.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(RemovedOpenFileRaceFixture.FileName));
            await pause.Reached.WaitAsync(_PauseTimeout, cancellationToken).ConfigureAwait(false);
            Task<COMPOUND4res> openTask = opener.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), OpenFile(), Nfs41WireOps.GetFh());
            _ = await Task.WhenAny(openTask, Task.Delay(_BlockedWindow, cancellationToken)).ConfigureAwait(false);
            pause.Resume();

            COMPOUND4res remove = await removeTask.ConfigureAwait(false);
            COMPOUND4res open = await openTask.ConfigureAwait(false);
            Nfs41WireAssert.Final(remove, nfsstat4.NFS4_OK, "REMOVE ordered before the OPEN");
            if (open.status == nfsstat4.NFS4_OK)
            {
                // Only acceptable if the file was kept for this open and stays readable through it.
                stateid4 stateId = open.resarray![OpenIndex].opopen!.resok4!.stateid!;
                byte[] handle = open.resarray![HandleIndex].opgetfh!.resok4!.@object!.Value!;
                COMPOUND4res read = await opener.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(stateId, 0UL, ReadCount)).ConfigureAwait(false);
                throw new InvalidOperationException(
                    "An OPEN racing a REMOVE succeeded on a file that was removed without being kept (kept files: "
                    + fixture.FileSystem.RetainedFileCount + ", READ through the open: " + read.status + ").");
            }

            Nfs41WireAssert.Final(open, nfsstat4.NFS4ERR_NOENT, "OPEN ordered after the REMOVE");
            Nfs41WireAssert.True(fixture.FileSystem.RetainedFileCount == 0, "No file may be kept when no open was granted.");
        }

        private static nfs_argop4 OpenFile()
        {
            return Nfs41WireOps.Open(
                RemovedOpenFileRaceFixture.FileName,
                (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH,
                (uint)Nfs41Constants.OPEN4_SHARE_DENY_NONE,
                Encoding.UTF8.GetBytes("race-owner"),
                create: false,
                createmode4.UNCHECKED4,
                verifier: null);
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            return client;
        }
    }
}
