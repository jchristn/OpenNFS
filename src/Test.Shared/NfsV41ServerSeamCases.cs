namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Storage-seam cases for the server-owned NFSv4.1 host over <see cref="OpaqueIdentityReferenceFileSystem"/>: the
    /// caller context reaches the host with the session and client ID, open and lock state follow the host's stable
    /// identity across renames (RFC 8881 Sections 8 and 9), an object unlinked while open stays usable until CLOSE, and
    /// READDIR pages from INfsDirectoryPaging with the RFC 8881 18.23 cookie rules.
    /// </summary>
    internal static class NfsV41ServerSeamCases
    {
        private const uint ReadDirectoryAttributeWordZero = (1u << 1) | (1u << 20);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                Create("Nfs41SeamCallerContextDeniesUid1000AllowsUid0", "NFSv4.1: the host sees the AUTH_SYS caller with version 4.1, session ID and client ID, and denies WRITE for uid 1000 but allows uid 0", CallerContextAsync),
                Create("Nfs41SeamOpenStateSurvivesRenameOfFileAndParent", "NFSv4.1: open state, a byte-range lock, and READ/WRITE through the open stateid survive renaming the file and its parent; LOOKUPP comes from the host", OpenSurvivesRenameAsync),
                Create("Nfs41SeamUnlinkedOpenFileReadableUntilClose", "NFSv4.1: a file removed while open stays readable through its filehandle until CLOSE, then is NFS4ERR_STALE", UnlinkedWhileOpenAsync),
                Create("Nfs41SeamPagedReadDirectoryLargeDirectory", "NFSv4.1: READDIR pages a 2,000-entry directory from the host with every entry exactly once and host cookies of 3 or more", PagedLargeDirectoryAsync),
                Create("Nfs41SeamReadDirectoryCookieRules", "NFSv4.1: cookies 1 and 2 are NFS4ERR_BAD_COOKIE, a stale verifier is NFS4ERR_NOT_SAME, and a maxcount that holds no entry is NFS4ERR_TOOSMALL", CookieRulesAsync),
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

        private static async Task CallerContextAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string fileId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "target.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("original"));
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);

            await using (Nfs41WireTestClient denied = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false))
            {
                denied.Uid = 1000;
                denied.Gid = 1000;
                await denied.EstablishAsync("seam-caller-1000", cancellationToken).ConfigureAwait(false);
                COMPOUND4res result = await denied.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Lookup("target.txt"),
                    Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, Encoding.ASCII.GetBytes("denied!!"), stable_how4.FILE_SYNC4)).ConfigureAwait(false);
                Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_ACCESS, "WRITE from uid 1000");
            }

            await using Nfs41WireTestClient allowed = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await allowed.EstablishAsync("seam-caller-0", cancellationToken).ConfigureAwait(false);
            COMPOUND4res written = await allowed.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("target.txt"),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, Encoding.ASCII.GetBytes("allowed!"), stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE from uid 0");
            Nfs41WireAssert.True(string.Equals(Encoding.ASCII.GetString(fileSystem.GetData(fileId)!), "allowed!", StringComparison.Ordinal), "Expected only the uid 0 write to reach the file.");

            IReadOnlyList<NfsCallerContext?> callers = fileSystem.WriteCallers;
            Nfs41WireAssert.True(callers.Count == 2, "Expected two WRITE requests at the host, saw " + callers.Count + ".");
            NfsCallerContext? first = callers[0];
            NfsCallerContext? second = callers[1];
            Nfs41WireAssert.True(first is not null && first.Uid == 1000U && second is not null && second.Uid == 0U, "Expected the host to see uid 1000 then uid 0.");
            Nfs41WireAssert.True(second!.ProtocolVersion == 4 && second.MinorVersion == 1, "Expected the caller context to report NFS 4.1, got " + second.ProtocolVersion + "." + second.MinorVersion + ".");
            Nfs41WireAssert.True(second.AuthFlavor == NfsAuthFlavor.Sys && second.AuthSys?.MachineName == "nfs41-wire-test", "Expected the AUTH_SYS credential in the caller context.");
            Nfs41WireAssert.True(second.SessionId.HasValue && second.SessionId.Value.ToArray().SequenceEqual(allowed.SessionId), "Expected the caller context to carry the SEQUENCE session ID.");
            Nfs41WireAssert.True(second.ClientId == allowed.ClientId, "Expected the caller context to carry the client ID.");
            Nfs41WireAssert.True(second.Transport == NfsTransportKind.Tcp && second.RemoteEndPoint is not null && second.LocalEndPoint is not null, "Expected TCP transport and both endpoints in the caller context.");
            NfsSeamSupport.RequireNoPathParsing(fileSystem);
        }

        private static async Task OpenSurvivesRenameAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("seam-rename", cancellationToken).ConfigureAwait(false);

            COMPOUND4res created = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh(), Nfs41WireOps.CreateDirectory("d"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE d");
            byte[] rootHandle = Handle(created, 2);
            byte[] directoryHandle = Handle(created, 4);

            COMPOUND4res opened = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(directoryHandle),
                Nfs41WireOps.Open("f", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, new byte[] { 1 }, true, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.Write(Nfs41WireOps.CurrentMarker(), 0, Encoding.ASCII.GetBytes("hello"), stable_how4.FILE_SYNC4),
                Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0, 5, Nfs41WireOps.CurrentMarker(), new byte[] { 2 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN, WRITE and LOCK");
            stateid4 openStateId = opened.resarray![2].opopen!.resok4!.stateid!;
            byte[] fileHandle = Handle(opened, 3);
            stateid4 lockStateId = opened.resarray![5].oplock!.resok4!.lock_stateid!;

            COMPOUND4res renamed = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(directoryHandle),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.Rename("f", "g"),
                Nfs41WireOps.PutFh(rootHandle),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.Rename("d", "e")).ConfigureAwait(false);
            Nfs41WireAssert.Final(renamed, nfsstat4.NFS4_OK, "RENAME f to g and d to e");

            COMPOUND4res after = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(fileHandle),
                Nfs41WireOps.Write(openStateId, 5, Encoding.ASCII.GetBytes("world"), stable_how4.FILE_SYNC4),
                Nfs41WireOps.Read(openStateId, 0, 64)).ConfigureAwait(false);
            Nfs41WireAssert.Final(after, nfsstat4.NFS4_OK, "WRITE and READ through the open stateid after renames");
            string text = Encoding.ASCII.GetString(after.resarray![3].opread!.resok4!.data!);
            Nfs41WireAssert.True(text == "helloworld", "Expected READ after renames to return 'helloworld', got '" + text + "'.");

            COMPOUND4res test = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(fileHandle),
                Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 0, 5, client.ClientId, new byte[] { 9 })).ConfigureAwait(false);
            Nfs41WireAssert.Final(test, nfsstat4.NFS4ERR_DENIED, "LOCKT from another owner after renames");

            COMPOUND4res fromFile = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false);
            Nfs41WireAssert.Final(fromFile, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP from a regular file (RFC 8881 18.14.3)");
            COMPOUND4res child = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.CreateDirectory("child"), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(child, nfsstat4.NFS4_OK, "LOOKUPP from a directory inside the renamed directory");
            Nfs41WireAssert.True(Handle(child, 4).SequenceEqual(directoryHandle), "Expected LOOKUPP to return the renamed parent's original filehandle.");
            COMPOUND4res grandParent = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(grandParent, nfsstat4.NFS4_OK, "LOOKUPP from the renamed directory");
            Nfs41WireAssert.True(Handle(grandParent, 3).SequenceEqual(rootHandle), "Expected LOOKUPP from the renamed directory to return the root filehandle.");
            COMPOUND4res aboveRoot = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false);
            Nfs41WireAssert.Final(aboveRoot, nfsstat4.NFS4ERR_NOENT, "LOOKUPP from the export root");

            COMPOUND4res lookups = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("e"), Nfs41WireOps.GetFh(), Nfs41WireOps.Lookup("g"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(lookups, nfsstat4.NFS4_OK, "LOOKUP e/g");
            Nfs41WireAssert.True(Handle(lookups, 3).SequenceEqual(directoryHandle) && Handle(lookups, 5).SequenceEqual(fileHandle), "Expected LOOKUP under the new names to return the original filehandles.");

            COMPOUND4res closed = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(fileHandle),
                Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0, 5, lockStateId),
                Nfs41WireOps.Close(openStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "LOCKU and CLOSE after renames");

            string fileId = fileSystem.FindChild(fileSystem.FindChild(OpaqueIdentityReferenceFileSystem.RootId, "e")!, "g")!;
            IReadOnlyList<string> events = fileSystem.ReferenceEvents;
            Nfs41WireAssert.True(
                events.Contains("retain:" + fileId) && events.Contains("release:" + fileId),
                "Expected the open to retain the object and CLOSE to release it, saw: " + string.Join(", ", events) + ".");
            NfsSeamSupport.RequireNoPathParsing(fileSystem);
        }

        private static async Task UnlinkedWhileOpenAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string fileId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "u.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("keep-me"));
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("seam-unlink", cancellationToken).ConfigureAwait(false);

            COMPOUND4res opened = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("u.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, new byte[] { 1 }, false, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN u.txt");
            stateid4 openStateId = opened.resarray![2].opopen!.resok4!.stateid!;
            byte[] fileHandle = Handle(opened, 3);

            COMPOUND4res removed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("u.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(removed, nfsstat4.NFS4_OK, "REMOVE of the open file");
            COMPOUND4res gone = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("u.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(gone, nfsstat4.NFS4ERR_NOENT, "LOOKUP after REMOVE");

            COMPOUND4res read = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.Read(openStateId, 0, 64)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ of the unlinked open file");
            Nfs41WireAssert.True(Encoding.ASCII.GetString(read.resarray![2].opread!.resok4!.data!) == "keep-me", "Expected the unlinked open file to keep its data.");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.Close(openStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE of the unlinked file");
            Nfs41WireAssert.True(!fileSystem.Exists(fileId), "Expected the host to drop the unlinked object once the last open was closed.");

            COMPOUND4res stale = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle)).ConfigureAwait(false);
            Nfs41WireAssert.Final(stale, nfsstat4.NFS4ERR_STALE, "PUTFH of the unlinked file after CLOSE");
            NfsSeamSupport.RequireNoPathParsing(fileSystem);
        }

        private static async Task PagedLargeDirectoryAsync(CancellationToken cancellationToken)
        {
            const int Count = 2000;
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string directoryId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "big", NfsPathKind.Directory);
            for (int index = 0; index < Count; index++)
            {
                fileSystem.Seed(directoryId, "entry-" + index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture), NfsPathKind.File);
            }

            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("seam-paging", cancellationToken).ConfigureAwait(false);
            COMPOUND4res lookup = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("big"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(lookup, nfsstat4.NFS4_OK, "LOOKUP big");
            byte[] directoryHandle = Handle(lookup, 3);

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0;
            byte[] verifier = new byte[8];
            int rounds = 0;
            while (true)
            {
                rounds++;
                Nfs41WireAssert.True(rounds < 1000, "READDIR did not reach the end of the directory.");
                COMPOUND4res page = await client.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutFh(directoryHandle),
                    Nfs41WireOps.ReadDirectory(cookie, verifier, 4096, ReadDirectoryAttributeWordZero)).ConfigureAwait(false);
                Nfs41WireAssert.Final(page, nfsstat4.NFS4_OK, "READDIR round " + rounds);
                READDIR4resok resok = page.resarray![2].opreaddir!.resok4!;
                verifier = resok.cookieverf!.Value!;
                for (entry4? entry = resok.reply!.entries; entry is not null; entry = entry.nextentry)
                {
                    ulong entryCookie = entry.cookie!.Value;
                    Nfs41WireAssert.True(entryCookie >= 3, "READDIR returned reserved cookie " + entryCookie + ".");
                    string name = Encoding.UTF8.GetString(entry.name!.Value!.Value!.Value!);
                    Nfs41WireAssert.True(seen.Add(name), "READDIR returned '" + name + "' twice.");
                    cookie = entryCookie;
                }

                if (resok.reply.eof)
                {
                    break;
                }
            }

            Nfs41WireAssert.True(seen.Count == Count, "Expected " + Count + " entries, saw " + seen.Count + ".");
            Nfs41WireAssert.True(rounds > 1, "Expected the directory to need more than one READDIR.");
            NfsSeamSupport.RequireNoPathParsing(fileSystem);
        }

        private static async Task CookieRulesAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string directoryId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "dir", NfsPathKind.Directory);
            for (int index = 0; index < 50; index++)
            {
                fileSystem.Seed(directoryId, "file-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), NfsPathKind.File);
            }

            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("seam-cookies", cancellationToken).ConfigureAwait(false);
            COMPOUND4res lookup = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("dir"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            byte[] directoryHandle = Handle(lookup, 3);

            for (ulong reserved = 1; reserved <= 2; reserved++)
            {
                COMPOUND4res bad = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.ReadDirectory(reserved, new byte[8], 4096, ReadDirectoryAttributeWordZero)).ConfigureAwait(false);
                Nfs41WireAssert.Final(bad, nfsstat4.NFS4ERR_BAD_COOKIE, "READDIR with cookie " + reserved);
            }

            COMPOUND4res first = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.ReadDirectory(0, new byte[8], 1024, ReadDirectoryAttributeWordZero)).ConfigureAwait(false);
            Nfs41WireAssert.Final(first, nfsstat4.NFS4_OK, "first READDIR page");
            READDIR4resok resok = first.resarray![2].opreaddir!.resok4!;
            Nfs41WireAssert.True(!resok.reply!.eof && resok.reply.entries is not null, "Expected a partial first page.");
            ulong lastCookie = 0;
            for (entry4? entry = resok.reply.entries; entry is not null; entry = entry.nextentry)
            {
                lastCookie = entry.cookie!.Value;
            }

            fileSystem.InvalidateCookies(directoryId);
            COMPOUND4res stale = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.ReadDirectory(lastCookie, resok.cookieverf!.Value!, 1024, ReadDirectoryAttributeWordZero)).ConfigureAwait(false);
            Nfs41WireAssert.Final(stale, nfsstat4.NFS4ERR_NOT_SAME, "READDIR with a stale cookie verifier");

            COMPOUND4res tooSmall = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.ReadDirectory(0, new byte[8], 40, ReadDirectoryAttributeWordZero)).ConfigureAwait(false);
            Nfs41WireAssert.Final(tooSmall, nfsstat4.NFS4ERR_TOOSMALL, "READDIR whose maxcount holds no entry");
            NfsSeamSupport.RequireNoPathParsing(fileSystem);
        }

        private static byte[] Handle(COMPOUND4res result, int index)
        {
            return result.resarray![index].opgetfh!.resok4!.@object!.Value!;
        }
    }
}
