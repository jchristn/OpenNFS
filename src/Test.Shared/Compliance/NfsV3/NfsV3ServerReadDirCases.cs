namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for READDIR and READDIRPLUS (RFC 1813 3.3.16 and 3.3.17).
    /// </summary>
    internal static class NfsV3ServerReadDirCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV3;

        private const int FileCount = 40;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "ReadDirListsEveryEntryAcrossPages", "RFC 1813 3.3.16: READDIR pages with cookies and cookieverf, lists every entry once with unique non-zero cookies and fileids, and sets eof on the last page", new[] { "READDIR" }, ReadDirAsync),
                ComplianceCases.Server(Protocol, "ReadDirWrongVerifierIsBadCookie", "RFC 1813 3.3.16: a non-zero cookie with a cookieverf the server did not issue is NFS3ERR_BAD_COOKIE", new[] { "READDIR" }, ReadDirBadCookieAsync, new[] { "READDIR:NFS3ERR_BAD_COOKIE" }),
                ComplianceCases.Server(Protocol, "ReadDirTinyCountIsTooSmall", "RFC 1813 3.3.16: a count too small for one entry is NFS3ERR_TOOSMALL", new[] { "READDIR" }, ReadDirTooSmallAsync, new[] { "READDIR:NFS3ERR_TOOSMALL" }),
                ComplianceCases.Server(Protocol, "ReadDirOfFileIsNotDir", "RFC 1813 3.3.16: READDIR of a regular file is NFS3ERR_NOTDIR", new[] { "READDIR" }, ReadDirNotDirAsync, new[] { "READDIR:NFS3ERR_NOTDIR" }),
                ComplianceCases.Server(Protocol, "ReadDirPlusReturnsHandlesAndAttributes", "RFC 1813 3.3.17: READDIRPLUS lists every entry across pages with name_attributes and name_handle matching LOOKUP", new[] { "READDIRPLUS" }, ReadDirPlusAsync),
                ComplianceCases.Server(Protocol, "ReadDirPlusWrongVerifierIsBadCookie", "RFC 1813 3.3.17: a non-zero cookie with a foreign cookieverf is NFS3ERR_BAD_COOKIE", new[] { "READDIRPLUS" }, ReadDirPlusBadCookieAsync, new[] { "READDIRPLUS:NFS3ERR_BAD_COOKIE" }),
                ComplianceCases.Server(Protocol, "ReadDirPlusTinyCountIsTooSmall", "RFC 1813 3.3.17: a maxcount too small for one entry is NFS3ERR_TOOSMALL", new[] { "READDIRPLUS" }, ReadDirPlusTooSmallAsync, new[] { "READDIRPLUS:NFS3ERR_TOOSMALL" }),
                ComplianceCases.Server(Protocol, "ReadDirPlusOfFileIsNotDir", "RFC 1813 3.3.17: READDIRPLUS of a regular file is NFS3ERR_NOTDIR", new[] { "READDIRPLUS" }, ReadDirPlusNotDirAsync, new[] { "READDIRPLUS:NFS3ERR_NOTDIR" }),
            };
        }

        private static void Populate(V3ComplianceServer server)
        {
            for (int index = 0; index < FileCount; index++)
            {
                File.WriteAllText(Path.Combine(server.ExportDirectory, "entry-" + index.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)), "x");
            }
        }

        private static void CheckNames(List<string> names, string context)
        {
            V3Expect.True(names.Count == names.Distinct().Count(), context + ": no entry may be listed twice across pages.");
            for (int index = 0; index < FileCount; index++)
            {
                string expected = "entry-" + index.ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
                V3Expect.True(names.Contains(expected), context + ": entry " + expected + " is missing.");
            }
        }

        private static Task ReadDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    List<string> names = new List<string>();
                    HashSet<ulong> cookies = new HashSet<ulong>();
                    ulong cookie = 0;
                    byte[] verifier = new byte[8];
                    bool eof = false;
                    int pages = 0;
                    while (!eof)
                    {
                        V3Expect.True(++pages < 100, "READDIR did not reach eof.");
                        READDIR3res result = await V3Nfs.ReadDirAsync(nfs, root, cookie, verifier, 512, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3_OK, "READDIR page " + pages);
                        V3Expect.PostOp(result.resok?.dir_attributes, ftype3.NF3DIR, "READDIR dir_attributes");
                        V3Expect.True(result.resok!.cookieverf?.Value?.Length == 8, "READDIR cookieverf is NFS3_COOKIEVERFSIZE (8) bytes.");
                        verifier = result.resok.cookieverf!.Value!;
                        entry3list? list = result.resok.reply!.entries;
                        int count = 0;
                        while (list?.Value is not null)
                        {
                            entry3 entry = list.Value;
                            names.Add(entry.name!.Value!);
                            ulong entryCookie = entry.cookie!.Value!.Value;
                            V3Expect.True(entryCookie != 0, "READDIR entry cookies must not be 0 (0 means the start of the directory).");
                            V3Expect.True(cookies.Add(entryCookie), "READDIR entry cookies must be unique, " + entryCookie + " repeats.");
                            V3Expect.True(entry.fileid?.Value?.Value is not null, "READDIR entry needs a fileid.");
                            cookie = entryCookie;
                            count++;
                            list = entry.nextentry;
                        }

                        eof = result.resok.reply.eof;
                        V3Expect.True(count > 0 || eof, "READDIR page without entries must set eof.");
                    }

                    V3Expect.True(pages > 1, "READDIR with count 512 over " + FileCount + " entries must take more than one page.");
                    CheckNames(names, "READDIR");
                },
                cancellationToken);
        }

        private static Task ReadDirBadCookieAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    READDIR3res first = await V3Nfs.ReadDirAsync(nfs, root, 0, new byte[8], 512, ct).ConfigureAwait(false);
                    ulong cookie = first.resok!.reply!.entries!.Value!.cookie!.Value!.Value;
                    byte[] foreign = first.resok.cookieverf!.Value!.Select(b => (byte)(b ^ 0xFF)).ToArray();
                    READDIR3res result = await V3Nfs.ReadDirAsync(nfs, root, cookie, foreign, 512, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_BAD_COOKIE, "READDIR with a foreign cookieverf");
                },
                cancellationToken);
        }

        private static Task ReadDirTooSmallAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    READDIR3res result = await V3Nfs.ReadDirAsync(nfs, root, 0, new byte[8], 8, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_TOOSMALL, "READDIR with count 8");
                },
                cancellationToken);
        }

        private static Task ReadDirNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    READDIR3res result = await V3Nfs.ReadDirAsync(nfs, file, 0, new byte[8], 4096, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "READDIR of a regular file");
                },
                cancellationToken);
        }

        private static Task ReadDirPlusAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    List<string> names = new List<string>();
                    ulong cookie = 0;
                    byte[] verifier = new byte[8];
                    bool eof = false;
                    int pages = 0;
                    while (!eof)
                    {
                        V3Expect.True(++pages < 100, "READDIRPLUS did not reach eof.");
                        READDIRPLUS3res result = await V3Nfs.ReadDirPlusAsync(nfs, root, cookie, verifier, 512, 2048, ct).ConfigureAwait(false);
                        V3Expect.Status(result.status, nfsstat3.NFS3_OK, "READDIRPLUS page " + pages);
                        V3Expect.PostOp(result.resok?.dir_attributes, ftype3.NF3DIR, "READDIRPLUS dir_attributes");
                        V3Expect.True(result.resok!.cookieverf?.Value?.Length == 8, "READDIRPLUS cookieverf is 8 bytes.");
                        verifier = result.resok.cookieverf!.Value!;
                        entryplus3list? list = result.resok.reply!.entries;
                        while (list?.Value is not null)
                        {
                            entryplus3 entry = list.Value;
                            string name = entry.name!.Value!;
                            names.Add(name);
                            cookie = entry.cookie!.Value!.Value;
                            V3Expect.True(cookie != 0, "READDIRPLUS entry cookies must not be 0.");
                            if (name.StartsWith("entry-", System.StringComparison.Ordinal))
                            {
                                V3Expect.PostOp(entry.name_attributes, ftype3.NF3REG, "READDIRPLUS name_attributes of " + name);
                                byte[] handle = V3Expect.PostOpHandle(entry.name_handle, "READDIRPLUS name_handle of " + name);
                                GETATTR3res byHandle = await V3Nfs.GetAttrAsync(nfs, handle, ct).ConfigureAwait(false);
                                V3Expect.True(byHandle.resok!.obj_attributes!.fileid!.Value!.Value == entry.fileid!.Value!.Value, "READDIRPLUS name_handle of " + name + " must name the listed fileid.");
                                V3Expect.True(entry.name_attributes!.attributes!.fileid!.Value!.Value == entry.fileid.Value.Value, "READDIRPLUS name_attributes.fileid must equal the entry fileid.");
                            }

                            list = entry.nextentry;
                        }

                        eof = result.resok.reply.eof;
                    }

                    V3Expect.True(pages > 1, "READDIRPLUS with maxcount 2048 over " + FileCount + " entries must take more than one page.");
                    CheckNames(names, "READDIRPLUS");
                },
                cancellationToken);
        }

        private static Task ReadDirPlusBadCookieAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    READDIRPLUS3res first = await V3Nfs.ReadDirPlusAsync(nfs, root, 0, new byte[8], 512, 2048, ct).ConfigureAwait(false);
                    ulong cookie = first.resok!.reply!.entries!.Value!.cookie!.Value!.Value;
                    byte[] foreign = first.resok.cookieverf!.Value!.Select(b => (byte)(b ^ 0xFF)).ToArray();
                    READDIRPLUS3res result = await V3Nfs.ReadDirPlusAsync(nfs, root, cookie, foreign, 512, 2048, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_BAD_COOKIE, "READDIRPLUS with a foreign cookieverf");
                },
                cancellationToken);
        }

        private static Task ReadDirPlusTooSmallAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    Populate(server);
                    READDIRPLUS3res result = await V3Nfs.ReadDirPlusAsync(nfs, root, 0, new byte[8], 8, 8, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_TOOSMALL, "READDIRPLUS with maxcount 8");
                },
                cancellationToken);
        }

        private static Task ReadDirPlusNotDirAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "f", ct).ConfigureAwait(false);
                    READDIRPLUS3res result = await V3Nfs.ReadDirPlusAsync(nfs, file, 0, new byte[8], 4096, 8192, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOTDIR, "READDIRPLUS of a regular file");
                },
                cancellationToken);
        }
    }
}
