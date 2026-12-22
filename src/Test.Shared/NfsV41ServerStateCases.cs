namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Wire cases for NFSv4.1 open, share, stateid and byte-range lock semantics on the server-owned host
    /// (RFC 8881 Sections 8.2, 9, 16.2.3.1.2, 18.10-18.12, 18.16, 18.18, 18.38, 18.48).
    /// </summary>
    internal static class NfsV41ServerStateCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                Create("Nfs41StateOpenWriteReadClose", "RFC 8881 18.16, 18.2: OPEN creates a file, WRITE and READ use the open stateid, CLOSE returns the invalid special stateid", OpenWriteReadCloseAsync),
                Create("Nfs41StateCurrentStateId", "RFC 8881 16.2.3.1.2: the current stateid set by OPEN is used by WRITE and CLOSE; without one the marker is NFS4ERR_BAD_STATEID", CurrentStateIdAsync),
                Create("Nfs41StateOpenGuardedExisting", "RFC 8881 18.16.3: GUARDED4 create of an existing file returns NFS4ERR_EXIST", GuardedExistingAsync),
                Create("Nfs41StateOpenExclusive41Verifier", "RFC 8881 18.16.3: EXCLUSIVE4_1 with the same verifier succeeds again, a different verifier is NFS4ERR_EXIST", Exclusive41Async),
                Create("Nfs41StateOpenNoCreateMissing", "RFC 8881 18.16.3: OPEN4_NOCREATE of a missing name is NFS4ERR_NOENT", NoCreateMissingAsync),
                Create("Nfs41StateOpenWrongType", "RFC 8881 18.16.3: OPEN of a directory is NFS4ERR_ISDIR and of a symbolic link NFS4ERR_SYMLINK", OpenWrongTypeAsync),
                Create("Nfs41StateOpenShareConflict", "RFC 8881 9.7: an OPEN whose access conflicts with another owner's deny is NFS4ERR_SHARE_DENIED", ShareConflictAsync),
                Create("Nfs41StateOpenNoDelegation", "RFC 8881 18.16.4: the server grants no delegation and reports OPEN_DELEGATE_NONE_EXT when one is wanted", NoDelegationAsync),
                Create("Nfs41StateOpenDowngrade", "RFC 8881 18.18.3: OPEN_DOWNGRADE to the modes of a subset of the owner's OPENs succeeds and bumps the seqid; other modes are NFS4ERR_INVAL; WRITE after downgrade is NFS4ERR_OPENMODE", DowngradeAsync),
                Create("Nfs41StateStateIdSequenceRules", "RFC 8881 8.2.2: an older seqid is NFS4ERR_OLD_STATEID, a newer one NFS4ERR_BAD_STATEID, and seqid 0 means the current one", StateIdSequenceAsync),
                Create("Nfs41StateAnonymousAndBypassStateIds", "RFC 8881 8.2.3: the anonymous stateid may WRITE unless a deny conflicts (NFS4ERR_LOCKED), and the bypass stateid may READ", SpecialStateIdsAsync),
                Create("Nfs41StateWriteWithReadOnlyOpen", "RFC 8881 18.32.3: WRITE with a read-only open stateid is NFS4ERR_OPENMODE", ReadOnlyOpenWriteAsync),
                Create("Nfs41StateLocks", "RFC 8881 18.10-18.12: LOCK, conflicting LOCK and LOCKT report NFS4ERR_DENIED with the holder, LOCKU releases, length 0 is NFS4ERR_INVAL", LocksAsync),
                Create("Nfs41StateCloseWithLocksHeld", "RFC 8881 18.2.3: CLOSE while the owner still holds locks is NFS4ERR_LOCKS_HELD", CloseLocksHeldAsync),
                Create("Nfs41StateFreeStateId", "RFC 8881 18.38.3: FREE_STATEID of a lock stateid with locks is NFS4ERR_LOCKS_HELD and succeeds once they are released", FreeStateIdAsync),
                Create("Nfs41StateTestStateId", "RFC 8881 18.48.3: TEST_STATEID reports each stateid; special stateids are NFS4ERR_BAD_STATEID", TestStateIdAsync),
                Create("Nfs41StateDelegReturnIsBadStateId", "RFC 8881 18.6: DELEGRETURN of a stateid that is not a delegation is NFS4ERR_BAD_STATEID", DelegReturnAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: NfsV41ServerSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: body);
        }

        private static async Task<COMPOUND4res> OpenAsync(Nfs41WireTestClient client, string name, uint access, uint deny, byte owner, bool create, createmode4 mode, byte[]? verifier, CancellationToken cancellationToken)
        {
            return await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, access, deny, new byte[] { owner }, create, mode, verifier),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
        }

        private static stateid4 OpenStateId(COMPOUND4res result)
        {
            return result.resarray![2].opopen!.resok4!.stateid!;
        }

        private static byte[] OpenHandle(COMPOUND4res result)
        {
            return result.resarray![3].opgetfh!.resok4!.@object!.Value!;
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            return client;
        }

        private static async Task OpenWriteReadCloseAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-basic", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "basic.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN create");
            OPEN4resok resok = opened.resarray![2].opopen!.resok4!;
            Nfs41WireAssert.True(resok.stateid!.seqid == 1, "A new open stateid must start at seqid 1 (RFC 8881 8.2.2).");
            Nfs41WireAssert.True(resok.delegation!.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE, "No delegation may be granted.");
            stateid4 stateId = resok.stateid;
            byte[] handle = OpenHandle(opened);

            COMPOUND4res written = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(handle),
                Nfs41WireOps.Write(stateId, 0, Encoding.ASCII.GetBytes("payload"), stable_how4.UNSTABLE4),
                Nfs41WireOps.Commit(0, 0),
                Nfs41WireOps.Read(stateId, 0, 100)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE, COMMIT, READ");
            WRITE4resok write = written.resarray![2].opwrite!.resok4!;
            Nfs41WireAssert.True(write.count!.Value == 7, "WRITE must report 7 bytes written.");
            Nfs41WireAssert.True(write.writeverf!.Value!.SequenceEqual(written.resarray![3].opcommit!.resok4!.writeverf!.Value!), "WRITE and COMMIT must return the same write verifier (RFC 8881 18.3.3).");
            READ4resok read = written.resarray![4].opread!.resok4!;
            Nfs41WireAssert.True(read.eof && Encoding.ASCII.GetString(read.data!) == "payload", "READ must return the written data with eof.");
            Nfs41WireAssert.True(File.ReadAllText(server.ExportPath("basic.txt")) == "payload", "The data must reach the host file.");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(stateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE");
            stateid4 returned = closed.resarray![2].opclose!.open_stateid!;
            Nfs41WireAssert.True(returned.seqid == uint.MaxValue && returned.other!.All(value => value == 0), "CLOSE must return the invalid special stateid (RFC 8881 8.2.3).");

            COMPOUND4res afterClose = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(stateId, 0, 10)).ConfigureAwait(false);
            Nfs41WireAssert.Final(afterClose, nfsstat4.NFS4ERR_BAD_STATEID, "READ with the closed stateid");
        }

        private static async Task CurrentStateIdAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-current", cancellationToken).ConfigureAwait(false);
            COMPOUND4res chained = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("current.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, new byte[] { 1 }, true, createmode4.UNCHECKED4, null),
                Nfs41WireOps.Write(Nfs41WireOps.CurrentMarker(), 0, Encoding.ASCII.GetBytes("abc"), stable_how4.FILE_SYNC4),
                Nfs41WireOps.Close(Nfs41WireOps.CurrentMarker())).ConfigureAwait(false);
            Nfs41WireAssert.Final(chained, nfsstat4.NFS4_OK, "OPEN, WRITE and CLOSE with the current stateid");

            COMPOUND4res none = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("current.txt"),
                Nfs41WireOps.Write(Nfs41WireOps.CurrentMarker(), 0, Encoding.ASCII.GetBytes("abc"), stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(none, nfsstat4.NFS4ERR_BAD_STATEID, "WRITE with the current-stateid marker and no current stateid");
        }

        private static async Task GuardedExistingAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("exists.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-guarded", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await OpenAsync(client, "exists.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.GUARDED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(result, 2, nfsstat4.NFS4ERR_EXIST, "GUARDED4 create of an existing file");
        }

        private static async Task Exclusive41Async(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-exclusive", cancellationToken).ConfigureAwait(false);
            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            COMPOUND4res first = await OpenAsync(client, "excl.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.EXCLUSIVE4_1, verifier, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(first, nfsstat4.NFS4_OK, "EXCLUSIVE4_1 create");
            Nfs41WireAssert.True(File.Exists(server.ExportPath("excl.txt")), "EXCLUSIVE4_1 must create the file.");
            COMPOUND4res retry = await OpenAsync(client, "excl.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.EXCLUSIVE4_1, verifier, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(retry, nfsstat4.NFS4_OK, "EXCLUSIVE4_1 retry with the same verifier");
            COMPOUND4res other = await OpenAsync(client, "excl.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 2, true, createmode4.EXCLUSIVE4_1, new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(other, 2, nfsstat4.NFS4ERR_EXIST, "EXCLUSIVE4_1 with a different verifier");
        }

        private static async Task NoCreateMissingAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-nocreate", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await OpenAsync(client, "missing.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(result, 2, nfsstat4.NFS4ERR_NOENT, "OPEN4_NOCREATE of a missing file");
        }

        private static async Task OpenWrongTypeAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            Directory.CreateDirectory(server.ExportPath("subdir"));
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-type", cancellationToken).ConfigureAwait(false);
            COMPOUND4res directory = await OpenAsync(client, "subdir", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(directory, 2, nfsstat4.NFS4ERR_ISDIR, "OPEN of a directory");

            COMPOUND4res link = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("link", "subdir")).ConfigureAwait(false);
            Nfs41WireAssert.Final(link, nfsstat4.NFS4_OK, "CREATE symbolic link");
            COMPOUND4res symlink = await OpenAsync(client, "link", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(symlink, 2, nfsstat4.NFS4ERR_SYMLINK, "OPEN of a symbolic link");
        }

        private static async Task ShareConflictAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("shared.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-share", cancellationToken).ConfigureAwait(false);
            COMPOUND4res first = await OpenAsync(client, "shared.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(first, nfsstat4.NFS4_OK, "OPEN read, deny write");
            COMPOUND4res conflict = await OpenAsync(client, "shared.txt", Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone, 2, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(conflict, 2, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN for write by another owner");
            COMPOUND4res reader = await OpenAsync(client, "shared.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 3, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(reader, nfsstat4.NFS4_OK, "OPEN for read by another owner");
            COMPOUND4res denyRead = await OpenAsync(client, "shared.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyRead, 4, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(denyRead, 2, nfsstat4.NFS4ERR_SHARE_DENIED, "OPEN denying read while others read");
        }

        private static async Task NoDelegationAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-deleg", cancellationToken).ConfigureAwait(false);
            const uint WantReadDelegation = 0x0001;
            COMPOUND4res opened = await OpenAsync(client, "deleg.txt", Nfs41WireOps.ShareAccessRead | WantReadDelegation << 8, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN wanting a read delegation");
            open_delegation4 delegation = opened.resarray![2].opopen!.resok4!.delegation!;
            Nfs41WireAssert.True(delegation.delegation_type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT, "Expected OPEN_DELEGATE_NONE_EXT when a delegation is wanted, got " + delegation.delegation_type + ".");
        }

        private static async Task DowngradeAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-downgrade", cancellationToken).ConfigureAwait(false);
            COMPOUND4res readOpen = await OpenAsync(client, "down.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(readOpen, nfsstat4.NFS4_OK, "OPEN read");
            COMPOUND4res opened = await OpenAsync(client, "down.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN both by the same owner");
            stateid4 stateId = OpenStateId(opened);
            byte[] handle = OpenHandle(opened);

            COMPOUND4res downgraded = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.OpenDowngrade(stateId, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false);
            Nfs41WireAssert.Final(downgraded, nfsstat4.NFS4_OK, "OPEN_DOWNGRADE to read");
            stateid4 readOnly = downgraded.resarray![2].opopen_downgrade!.resok4!.open_stateid!;
            Nfs41WireAssert.True(readOnly.seqid == stateId.seqid + 1 && readOnly.other!.SequenceEqual(stateId.other!), "OPEN_DOWNGRADE must keep the stateid and bump its seqid.");

            COMPOUND4res write = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Write(readOnly, 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(write, nfsstat4.NFS4ERR_OPENMODE, "WRITE after downgrading to read");

            COMPOUND4res invalid = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.OpenDowngrade(readOnly, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite)).ConfigureAwait(false);
            Nfs41WireAssert.Final(invalid, nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to a deny never held");
            COMPOUND4res never = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.OpenDowngrade(readOnly, Nfs41WireOps.ShareAccessWrite, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false);
            Nfs41WireAssert.Final(never, nfsstat4.NFS4ERR_INVAL, "OPEN_DOWNGRADE to an access no remaining OPEN holds");
        }

        private static async Task StateIdSequenceAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-seqid", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "seq.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            stateid4 first = OpenStateId(opened);
            byte[] handle = OpenHandle(opened);
            COMPOUND4res upgraded = await OpenAsync(client, "seq.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            stateid4 second = OpenStateId(upgraded);
            Nfs41WireAssert.True(second.other!.SequenceEqual(first.other!) && second.seqid == first.seqid + 1, "A second OPEN by the same owner must return the same stateid with the next seqid.");

            COMPOUND4res old = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(first, 0, 1)).ConfigureAwait(false);
            Nfs41WireAssert.Final(old, nfsstat4.NFS4ERR_OLD_STATEID, "READ with the older seqid");
            COMPOUND4res future = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.StateId(second.seqid + 5, second.other!), 0, 1)).ConfigureAwait(false);
            Nfs41WireAssert.Final(future, nfsstat4.NFS4ERR_BAD_STATEID, "READ with a seqid from the future");
            COMPOUND4res zero = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.StateId(0, second.other!), 0, 1)).ConfigureAwait(false);
            Nfs41WireAssert.Final(zero, nfsstat4.NFS4_OK, "READ with seqid 0");
            COMPOUND4res unknown = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.StateId(1, Enumerable.Repeat((byte)0x5A, 12).ToArray()), 0, 1)).ConfigureAwait(false);
            Nfs41WireAssert.Final(unknown, nfsstat4.NFS4ERR_BAD_STATEID, "READ with an unknown stateid");
        }

        private static async Task SpecialStateIdsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("special.txt"), "special");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-special", cancellationToken).ConfigureAwait(false);
            COMPOUND4res anonymous = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("special.txt"),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, Encoding.ASCII.GetBytes("S"), stable_how4.FILE_SYNC4),
                Nfs41WireOps.Read(Nfs41WireOps.Bypass(), 0, 100)).ConfigureAwait(false);
            Nfs41WireAssert.Final(anonymous, nfsstat4.NFS4_OK, "anonymous WRITE and bypass READ");

            COMPOUND4res denier = await OpenAsync(client, "special.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyWrite, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(denier, nfsstat4.NFS4_OK, "OPEN deny write");
            COMPOUND4res locked = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(OpenHandle(denier)),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, Encoding.ASCII.GetBytes("S"), stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(locked, nfsstat4.NFS4ERR_LOCKED, "anonymous WRITE against a deny-write open");
        }

        private static async Task ReadOnlyOpenWriteAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            File.WriteAllText(server.ExportPath("ro.txt"), "x");
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-openmode", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "ro.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, 1, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            COMPOUND4res write = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(OpenHandle(opened)), Nfs41WireOps.Write(OpenStateId(opened), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(write, nfsstat4.NFS4ERR_OPENMODE, "WRITE with a read-only open");
        }

        private static async Task LocksAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-locks", cancellationToken).ConfigureAwait(false);
            COMPOUND4res first = await OpenAsync(client, "locks.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            COMPOUND4res second = await OpenAsync(client, "locks.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 2, false, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            byte[] handle = OpenHandle(first);

            COMPOUND4res locked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 100, OpenStateId(first), new byte[] { 0xA1 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(locked, nfsstat4.NFS4_OK, "LOCK 0-100");
            stateid4 lockStateId = locked.resarray![2].oplock!.resok4!.lock_stateid!;
            Nfs41WireAssert.True(lockStateId.seqid == 1, "A new lock stateid must start at seqid 1.");

            COMPOUND4res conflict = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.READ_LT, 50, 10, OpenStateId(second), new byte[] { 0xB2 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(conflict, nfsstat4.NFS4ERR_DENIED, "conflicting LOCK from another owner");
            LOCK4denied denied = conflict.resarray![2].oplock!.denied!;
            Nfs41WireAssert.True(denied.offset!.Value == 0 && denied.length!.Value == 100 && denied.locktype == nfs_lock_type4.WRITE_LT, "LOCK4denied must describe the holder's lock.");
            Nfs41WireAssert.True(denied.owner!.Value!.clientid!.Value == client.ClientId && denied.owner.Value.owner!.SequenceEqual(new byte[] { 0xA1 }), "LOCK4denied must name the holder's client ID and owner (RFC 8881 18.10.4).");

            COMPOUND4res test = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 99, 1, client.ClientId, new byte[] { 0xC3 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(test, nfsstat4.NFS4ERR_DENIED, "LOCKT overlapping the lock");
            COMPOUND4res free = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 100, 10, client.ClientId, new byte[] { 0xC3 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(free, nfsstat4.NFS4_OK, "LOCKT just past the lock");
            COMPOUND4res zero = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockExistingOwner(nfs_lock_type4.WRITE_LT, 200, 0, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(zero, nfsstat4.NFS4ERR_INVAL, "LOCK with length 0");

            COMPOUND4res unlocked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 100, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(unlocked, nfsstat4.NFS4_OK, "LOCKU");
            Nfs41WireAssert.True(unlocked.resarray![2].oplocku!.lock_stateid!.seqid == 2, "LOCKU must bump the lock stateid seqid.");
            COMPOUND4res now = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.READ_LT, 50, 10, OpenStateId(second), new byte[] { 0xB2 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(now, nfsstat4.NFS4_OK, "LOCK after the conflicting lock was released");
        }

        private static async Task CloseLocksHeldAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-locks-held", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "held.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            byte[] handle = OpenHandle(opened);
            COMPOUND4res locked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, OpenStateId(opened), new byte[] { 7 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(locked, nfsstat4.NFS4_OK, "LOCK");
            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(OpenStateId(opened))).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4ERR_LOCKS_HELD, "CLOSE with a lock held");
        }

        private static async Task FreeStateIdAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-free", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "free.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            byte[] handle = OpenHandle(opened);
            COMPOUND4res locked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 10, OpenStateId(opened), new byte[] { 7 })).ConfigureAwait(false);
            stateid4 lockStateId = locked.resarray![2].oplock!.resok4!.lock_stateid!;

            COMPOUND4res held = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.FreeStateId(lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(held, nfsstat4.NFS4ERR_LOCKS_HELD, "FREE_STATEID with locks");
            COMPOUND4res unlocked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 10, lockStateId)).ConfigureAwait(false);
            stateid4 afterUnlock = unlocked.resarray![2].oplocku!.lock_stateid!;
            COMPOUND4res freed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.FreeStateId(afterUnlock)).ConfigureAwait(false);
            Nfs41WireAssert.Final(freed, nfsstat4.NFS4_OK, "FREE_STATEID without locks");
            COMPOUND4res tested = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.TestStateIds(afterUnlock)).ConfigureAwait(false);
            nfsstat4[] codes = tested.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes!;
            Nfs41WireAssert.True(codes.Length == 1 && codes[0] == nfsstat4.NFS4ERR_BAD_STATEID, "A freed stateid must test as NFS4ERR_BAD_STATEID.");
            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Close(OpenStateId(opened))).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE after FREE_STATEID");
        }

        private static async Task TestStateIdAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-test", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "test.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            stateid4 valid = OpenStateId(opened);
            COMPOUND4res tested = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.TestStateIds(valid, Nfs41WireOps.StateId(1, Enumerable.Repeat((byte)0x33, 12).ToArray()), Nfs41WireOps.Anonymous(), Nfs41WireOps.StateId(valid.seqid + 3, valid.other!))).ConfigureAwait(false);
            Nfs41WireAssert.Final(tested, nfsstat4.NFS4_OK, "TEST_STATEID");
            nfsstat4[] codes = tested.resarray![1].optest_stateid!.tsr_resok4!.tsr_status_codes!;
            Nfs41WireAssert.True(codes.Length == 4, "TEST_STATEID must return one code per stateid.");
            Nfs41WireAssert.True(codes[0] == nfsstat4.NFS4_OK, "A valid stateid must test NFS4_OK, got " + codes[0] + ".");
            Nfs41WireAssert.True(codes[1] == nfsstat4.NFS4ERR_BAD_STATEID, "An unknown stateid must test NFS4ERR_BAD_STATEID, got " + codes[1] + ".");
            Nfs41WireAssert.True(codes[2] == nfsstat4.NFS4ERR_BAD_STATEID, "A special stateid must test NFS4ERR_BAD_STATEID, got " + codes[2] + ".");
            Nfs41WireAssert.True(codes[3] == nfsstat4.NFS4ERR_BAD_STATEID, "A future seqid must test NFS4ERR_BAD_STATEID, got " + codes[3] + ".");
        }

        private static async Task DelegReturnAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await ConnectAsync(server, "state-delegreturn", cancellationToken).ConfigureAwait(false);
            COMPOUND4res opened = await OpenAsync(client, "dr.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, 1, true, createmode4.UNCHECKED4, null, cancellationToken).ConfigureAwait(false);
            COMPOUND4res returned = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(OpenHandle(opened)),
                new nfs_argop4 { argop = nfs_opnum4.OP_DELEGRETURN, opdelegreturn = new DELEGRETURN4args { deleg_stateid = OpenStateId(opened) } }).ConfigureAwait(false);
            Nfs41WireAssert.Final(returned, nfsstat4.NFS4ERR_BAD_STATEID, "DELEGRETURN of an open stateid");
        }
    }
}
