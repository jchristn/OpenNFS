namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsSeamSupport;

    /// <summary>
    /// Directory paging cases: host-paged READDIR / READDIRPLUS (RFC 1813 3.3.16, 3.3.17) and NFSv4.0 READDIR
    /// (RFC 7530 16.24) over large directories, reserved cookies, stale verifiers, and NFS4ERR_TOOSMALL.
    /// </summary>
    internal static class NfsSeamPagingCases
    {
        internal const int LargeDirectoryEntryCount = 5000;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "PagedReadDirectoryV3LargeDirectory",
                    displayName: "NFSv3: READDIR and READDIRPLUS page a 5,000-entry directory from the host with every entry exactly once",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteV3LargeDirectoryAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "PagedReadDirectoryV40LargeDirectory",
                    displayName: "NFSv4.0: READDIR pages a 5,000-entry directory from the host with every entry exactly once",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteV40LargeDirectoryAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "ReadDirectoryV40ReservedCookies",
                    displayName: "NFSv4.0: READDIR never returns cookies 0, 1, or 2 and rejects cookies 1 and 2 with NFS4ERR_BAD_COOKIE (paged and listing hosts)",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteReservedCookiesAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "ReadDirectoryStaleVerifier",
                    displayName: "A stale cookie verifier is NFS4ERR_NOT_SAME on NFSv4.0 (paged and listing hosts) and NFS3ERR_BAD_COOKIE on NFSv3",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteStaleVerifierAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "ReadDirectoryV40TooSmall",
                    displayName: "NFSv4.0: READDIR whose maxcount cannot hold one entry is NFS4ERR_TOOSMALL",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteTooSmallAsync),
            };
        }

        internal static string SeedLargeDirectory(OpaqueIdentityReferenceFileSystem fileSystem, string name)
        {
            string directoryId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, name, NfsPathKind.Directory);
            for (int index = 0; index < LargeDirectoryEntryCount; index++)
            {
                fileSystem.Seed(directoryId, "file-" + index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + ".dat", NfsPathKind.File);
            }

            return directoryId;
        }

        private static async Task ExecuteV3LargeDirectoryAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            SeedLargeDirectory(fileSystem, "big");
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(server, "0.0.0.0", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            await using OpenNfsClient client = CreateClient(nfsPort, mountPort, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
            OpenNfsV3LookupResult big = await client.Directories.LookupV3Async(mount.RootFileHandle.ToArray(), "big", cancellationToken).ConfigureAwait(false);
            byte[] bigHandle = big.ObjectFileHandle.ToArray();

            List<string> names = new List<string>();
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            int pages = 0;
            while (true)
            {
                OpenNfsV3ReadDirectoryResult page = await client.Directories.ReadDirectoryV3Async(bigHandle, cookie, verifier, 8192U, cancellationToken).ConfigureAwait(false);
                Require(page.IsSuccess, "READDIR page " + pages + " failed: " + page.Status);
                pages++;
                foreach (OpenNfsV3DirectoryEntry entry in page.Entries)
                {
                    Require(entry.Cookie >= 3UL, "Expected host cookies (>= 3), got " + entry.Cookie + ".");
                    names.Add(entry.Name);
                    cookie = entry.Cookie;
                }

                verifier = page.CookieVerifier.ToArray();
                if (page.EndOfFile)
                {
                    break;
                }

                Require(page.Entries.Count > 0, "READDIR returned an empty page that was not the end.");
            }

            RequireAllNames(names, "READDIR");
            Require(pages > 1, "Expected the 5,000-entry listing to need several pages.");

            List<string> plusNames = new List<string>();
            cookie = 0UL;
            verifier = new byte[8];
            while (true)
            {
                OpenNfsV3ReadDirectoryPlusResult page = await client.Directories.ReadDirectoryPlusV3Async(bigHandle, cookie, verifier, 4096U, 32768U, cancellationToken).ConfigureAwait(false);
                Require(page.IsSuccess, "READDIRPLUS failed: " + page.Status);
                foreach (OpenNfsV3DirectoryPlusEntry entry in page.Entries)
                {
                    Require(entry.FileHandle.Length > 0 && entry.Attributes is not null, "Expected READDIRPLUS entries to carry a filehandle and attributes.");
                    plusNames.Add(entry.Name);
                    cookie = entry.Cookie;
                }

                verifier = page.CookieVerifier.ToArray();
                if (page.EndOfFile)
                {
                    break;
                }

                Require(page.Entries.Count > 0, "READDIRPLUS returned an empty page that was not the end.");
            }

            RequireAllNames(plusNames, "READDIRPLUS");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task ExecuteV40LargeDirectoryAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            SeedLargeDirectory(fileSystem, "big");
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfsPort);
            await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            byte[] bigHandle = (await client.Directories.LookupV40Async(rootHandle, "big", cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();

            List<string> names = new List<string>();
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            int pages = 0;
            while (true)
            {
                OpenNfsV40ReadDirectoryResult page = await client.Directories.ReadDirectoryV40Async(bigHandle, cookie, verifier, 8192U, cancellationToken).ConfigureAwait(false);
                Require(page.IsSuccess, "READDIR page " + pages + " failed: " + page.Status);
                pages++;
                foreach (OpenNfsV40DirectoryEntry entry in page.Entries)
                {
                    Require(entry.Cookie >= 3UL, "RFC 7530 16.24.4: cookies 0, 1 and 2 must not be returned, got " + entry.Cookie + ".");
                    names.Add(entry.Name);
                    cookie = entry.Cookie;
                }

                verifier = page.CookieVerifier.ToArray();
                if (page.EndOfFile)
                {
                    break;
                }

                Require(page.Entries.Count > 0, "READDIR returned an empty page that was not the end.");
            }

            RequireAllNames(names, "NFSv4.0 READDIR");
            Require(pages > 1, "Expected the 5,000-entry listing to need several pages.");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task ExecuteReservedCookiesAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem paged = new OpaqueIdentityReferenceFileSystem();
            paged.Seed(OpaqueIdentityReferenceFileSystem.RootId, "one", NfsPathKind.File);
            paged.Seed(OpaqueIdentityReferenceFileSystem.RootId, "two", NfsPathKind.File);
            await CheckReservedCookiesAsync(CreateServer(paged, OpaqueIdentityReferenceFileSystem.RootId), "paged host", cancellationToken).ConfigureAwait(false);

            DictionaryNfsFileSystem listing = new DictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\seam"] = NfsPathKind.Directory,
                    [@"C:\seam\one"] = NfsPathKind.File,
                    [@"C:\seam\two"] = NfsPathKind.File,
                });
            await CheckReservedCookiesAsync(CreateServer(listing, @"C:\seam"), "listing host", cancellationToken).ConfigureAwait(false);
        }

        private static async Task CheckReservedCookiesAsync(OpenNfsServer server, string label, CancellationToken cancellationToken)
        {
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfsPort);
            await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();

            COMPOUND4res full = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(0UL, new byte[8], 4096U, 4096U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(full.status, nfsstat4.NFS4_OK, label + ": READDIR from cookie 0");
            READDIR4resok resok = full.resarray![1].opreaddir!.resok4!;
            List<ulong> cookies = new List<ulong>();
            for (entry4? entry = resok.reply!.entries; entry is not null; entry = entry.nextentry)
            {
                cookies.Add(entry.cookie!.Value);
            }

            Require(cookies.Count == 2 && cookies.All(static value => value >= 3UL), label + ": expected two entries with cookies >= 3 (RFC 7530 16.24.4), got [" + string.Join(", ", cookies) + "].");

            COMPOUND4res resumed = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(cookies[0], resok.cookieverf!.Value!, 4096U, 4096U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(resumed.status, nfsstat4.NFS4_OK, label + ": READDIR resumed from the first cookie");
            entry4? resumedEntry = resumed.resarray![1].opreaddir!.resok4!.reply!.entries;
            Require(resumedEntry is not null && resumedEntry.nextentry is null && resumedEntry.cookie!.Value == cookies[1], label + ": expected resuming after the first cookie to return only the second entry.");

            foreach (ulong reserved in new[] { 1UL, 2UL })
            {
                COMPOUND4res rejected = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(reserved, resok.cookieverf!.Value!, 4096U, 4096U) }, cancellationToken).ConfigureAwait(false);
                RequireStatus(rejected.status, nfsstat4.NFS4ERR_BAD_COOKIE, label + ": READDIR with reserved cookie " + reserved);
            }
        }

        private static async Task ExecuteStaleVerifierAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem paged = new OpaqueIdentityReferenceFileSystem();
            string bigId = SeedLargeDirectory(paged, "big");
            OpenNfsServer pagedServer = CreateServer(paged, OpaqueIdentityReferenceFileSystem.RootId);

            int nfsPort = ReservePort();
            await using (OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(pagedServer, "0.0.0.0", nfsPort))
            {
                await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
                byte[] bigHandle = (await client.Directories.LookupV40Async(rootHandle, "big", cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
                READDIR4resok firstPage = await ReadFirstPageV40Async(client, bigHandle, cancellationToken).ConfigureAwait(false);
                paged.InvalidateCookies(bigId);
                COMPOUND4res stale = await ExecuteRawAsync(client, new[] { PutFh(bigHandle), ReadDirectory(LastCookie(firstPage), firstPage.cookieverf!.Value!, 1024U, 1024U) }, cancellationToken).ConfigureAwait(false);
                RequireStatus(stale.status, nfsstat4.NFS4ERR_NOT_SAME, "Paged host: READDIR with a stale verifier (RFC 7530 16.24.4)");
            }

            int mountPort = ReservePort();
            int v3Port = ReservePort();
            await using (OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(pagedServer, "0.0.0.0", mountPort, v3Port, nlmPort: 0, nsmPort: 0))
            {
                await using OpenNfsClient client = CreateClient(v3Port, mountPort, 0U, 0U);
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
                byte[] bigHandle = (await client.Directories.LookupV3Async(mount.RootFileHandle.ToArray(), "big", cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
                OpenNfsV3ReadDirectoryResult first = await client.Directories.ReadDirectoryV3Async(bigHandle, 0UL, new byte[8], 1024U, cancellationToken).ConfigureAwait(false);
                Require(first.IsSuccess && first.Entries.Count > 0 && !first.EndOfFile, "Expected a first NFSv3 page.");
                paged.InvalidateCookies(bigId);
                OpenNfsV3ReadDirectoryResult stale = await client.Directories.ReadDirectoryV3Async(bigHandle, first.Entries[first.Entries.Count - 1].Cookie, first.CookieVerifier.ToArray(), 1024U, cancellationToken).ConfigureAwait(false);
                Require(stale.Status == OpenNfsV3Status.BadCookie, "Expected NFS3ERR_BAD_COOKIE for a stale NFSv3 verifier (RFC 1813 3.3.16), got " + stale.Status + ".");
            }

            Dictionary<string, NfsPathKind> kinds = new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
            {
                [@"C:\listing"] = NfsPathKind.Directory,
            };
            for (int index = 0; index < 200; index++)
            {
                kinds[@"C:\listing\entry-" + index.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)] = NfsPathKind.File;
            }

            DictionaryNfsFileSystem listing = new DictionaryNfsFileSystem(kinds);
            int listingPort = ReservePort();
            await using (OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(CreateServer(listing, @"C:\listing"), "0.0.0.0", listingPort))
            {
                await using OpenNfsClient client = CreateClient(listingPort, 0, 0U, 0U);
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
                READDIR4resok firstPage = await ReadFirstPageV40Async(client, rootHandle, cancellationToken).ConfigureAwait(false);
                OpenNfsV40CreateResult created = await client.Directories.CreateDirectoryV40Async(rootHandle, "aaa-new", cancellationToken).ConfigureAwait(false);
                Require(created.IsSuccess, "CREATE in the listing host failed: " + created.Status);
                COMPOUND4res stale = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(LastCookie(firstPage), firstPage.cookieverf!.Value!, 1024U, 1024U) }, cancellationToken).ConfigureAwait(false);
                RequireStatus(stale.status, nfsstat4.NFS4ERR_NOT_SAME, "Listing host: READDIR after the directory changed (RFC 7530 16.24.4)");
            }
        }

        private static async Task<READDIR4resok> ReadFirstPageV40Async(OpenNfsClient client, byte[] directoryHandle, CancellationToken cancellationToken)
        {
            COMPOUND4res first = await ExecuteRawAsync(client, new[] { PutFh(directoryHandle), ReadDirectory(0UL, new byte[8], 1024U, 1024U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(first.status, nfsstat4.NFS4_OK, "First READDIR page");
            READDIR4resok resok = first.resarray![1].opreaddir!.resok4!;
            Require(!resok.reply!.eof && resok.reply.entries is not null, "Expected a first page that is not the end.");
            return resok;
        }

        private static ulong LastCookie(READDIR4resok page)
        {
            ulong lastCookie = 0UL;
            for (entry4? entry = page.reply!.entries; entry is not null; entry = entry.nextentry)
            {
                lastCookie = entry.cookie!.Value;
            }

            return lastCookie;
        }

        private static async Task ExecuteTooSmallAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem paged = new OpaqueIdentityReferenceFileSystem();
            paged.Seed(OpaqueIdentityReferenceFileSystem.RootId, "a-rather-long-entry-name-that-cannot-fit.txt", NfsPathKind.File);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(CreateServer(paged, OpaqueIdentityReferenceFileSystem.RootId), "0.0.0.0", nfsPort);
            await using OpenNfsClient client = CreateClient(nfsPort, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            byte[] rootHandle = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();

            foreach (uint maxCount in new[] { 8U, 40U })
            {
                COMPOUND4res tooSmall = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(0UL, new byte[8], maxCount, maxCount) }, cancellationToken).ConfigureAwait(false);
                RequireStatus(tooSmall.status, nfsstat4.NFS4ERR_TOOSMALL, "READDIR with maxcount " + maxCount + " (RFC 7530 16.24.4)");
            }

            COMPOUND4res fits = await ExecuteRawAsync(client, new[] { PutFh(rootHandle), ReadDirectory(0UL, new byte[8], 4096U, 4096U) }, cancellationToken).ConfigureAwait(false);
            RequireStatus(fits.status, nfsstat4.NFS4_OK, "READDIR with room for the entry");
        }

        private static void RequireAllNames(IReadOnlyList<string> names, string what)
        {
            HashSet<string> unique = new HashSet<string>(names, StringComparer.Ordinal);
            Require(
                names.Count == LargeDirectoryEntryCount && unique.Count == LargeDirectoryEntryCount,
                what + ": expected " + LargeDirectoryEntryCount + " distinct entries, got " + names.Count + " (" + unique.Count + " distinct).");
        }
    }
}
