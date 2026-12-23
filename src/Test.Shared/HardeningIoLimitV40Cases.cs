namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV40SuitePayloadSupport;
    using static Test.Shared.NfsV40SuiteRequestSupport;

    /// <summary>
    /// NFSv4.0 READ, WRITE and READDIR held to maxread, maxwrite and maxcount (RFC 7530 Sections 5.8.2, 16.23, 16.24, 16.36).
    /// </summary>
    internal static class HardeningIoLimitV40Cases
    {
        private const int MaximumIoSize = HardeningIoLimitV3Cases.MaximumIoSize;
        private const int DirectoryEntryCount = 200;
        private const int BigFileLength = 10000;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                HardeningIoLimitSuites.Case(
                    "V40ReadAboveMaxreadIsShortRead",
                    "RFC 7530 5.8.2 and 16.23.4: maxread and maxwrite report MaximumIoSize; a READ count of 0xFFFFFFFF returns at most maxread bytes, the host is never asked for more, and the next READ is served",
                    ReadAboveMaxreadAsync),
                HardeningIoLimitSuites.Case(
                    "V40WriteAboveMaxwriteWritesPrefix",
                    "RFC 7530 16.36.4: a WRITE carrying more than maxwrite writes maxwrite bytes and reports that count; the file holds exactly the prefix",
                    WriteAboveMaxwriteAsync),
                HardeningIoLimitSuites.Case(
                    "V40ReadDirReplyNeverExceedsMaxcount",
                    "RFC 7530 16.24.4: every READDIR4res fits in maxcount (and in MaximumIoSize for a huge maxcount), paging returns every entry once, and a maxcount too small for one entry is NFS4ERR_TOOSMALL",
                    ReadDirectoryBoundsAsync),
                HardeningIoLimitSuites.Case(
                    "V40ReadDirSizeFuzz",
                    "Fuzz: random cookie and maxcount for NFSv4.0 READDIR never give a READDIR4res larger than maxcount, and NFS4ERR_TOOSMALL only when one entry cannot fit",
                    ReadDirectorySizeFuzzAsync),
            };
        }

        private static async Task<HardeningIoV40Fixture> CreateFixtureAsync(CancellationToken cancellationToken)
        {
            Dictionary<string, NfsPathKind> paths = new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
            {
                [@"C:\exports"] = NfsPathKind.Directory,
                [@"C:\exports\docs"] = NfsPathKind.Directory,
                [@"C:\exports\docs\notes.txt"] = NfsPathKind.File,
                [@"C:\exports\docs\big.bin"] = NfsPathKind.File,
                [@"C:\exports\list"] = NfsPathKind.Directory,
            };
            Dictionary<string, byte[]> contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [@"C:\exports\docs\notes.txt"] = Array.Empty<byte>(),
                [@"C:\exports\docs\big.bin"] = CreatePattern(BigFileLength),
            };
            for (int index = 0; index < DirectoryEntryCount; index++)
            {
                string path = @"C:\exports\list\entry-" + index.ToString("D3", CultureInfo.InvariantCulture) + ".txt";
                paths.Add(path, NfsPathKind.File);
                contents.Add(path, new byte[] { 1 });
            }

            IoSizeRecordingNfsFileSystem fileSystem = new IoSizeRecordingNfsFileSystem(new DictionaryNfsFileSystem(paths, contents));
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", @"C:\exports")
                .WithMaximumIoSize(MaximumIoSize)
                .Build();
            Nfs40CompoundService service = new Nfs40CompoundService(server);
            NfsFileHandle docs = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\docs"), cancellationToken).ConfigureAwait(false);
            NfsFileHandle notes = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\docs\notes.txt"), cancellationToken).ConfigureAwait(false);
            NfsFileHandle big = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\docs\big.bin"), cancellationToken).ConfigureAwait(false);
            NfsFileHandle list = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\exports\list"), cancellationToken).ConfigureAwait(false);
            return new HardeningIoV40Fixture(fileSystem, service, docs, notes, big, list);
        }

        private static async Task ReadAboveMaxreadAsync(CancellationToken cancellationToken)
        {
            HardeningIoV40Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);

            COMPOUND4res attributes = await SendAsync(
                fixture,
                0x4F400001,
                cancellationToken,
                CreatePutFileHandleArgop(fixture.BigFile),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_GETATTR,
                    opgetattr = new GETATTR4args
                    {
                        attr_request = new bitmap4
                        {
                            Value = new[] { (1U << (int)Nfs40Constants.FATTR4_MAXREAD) | (1U << (int)Nfs40Constants.FATTR4_MAXWRITE) },
                        },
                    },
                }).ConfigureAwait(false);
            byte[] values = attributes.resarray?[1].opgetattr?.resok4?.obj_attributes?.attr_vals?.Value ?? Array.Empty<byte>();
            Require(
                attributes.status == nfsstat4.NFS4_OK
                    && values.Length == 16
                    && BinaryPrimitives.ReadUInt64BigEndian(values.AsSpan(0, 8)) == MaximumIoSize
                    && BinaryPrimitives.ReadUInt64BigEndian(values.AsSpan(8, 8)) == MaximumIoSize,
                "GETATTR must report maxread and maxwrite equal to MaximumIoSize " + MaximumIoSize + ".");

            READ4res oversized = await ReadAsync(fixture, 0x4F400002, 0UL, uint.MaxValue, cancellationToken).ConfigureAwait(false);
            Require(
                oversized.status == nfsstat4.NFS4_OK && oversized.resok4?.data?.Length == MaximumIoSize && !oversized.resok4.eof,
                "READ with count 0xFFFFFFFF must return exactly maxread bytes and eof false; got " + oversized.status + " length " + (oversized.resok4?.data?.Length ?? -1) + ".");
            Require(fixture.FileSystem.LargestReadCount <= MaximumIoSize, "The host was asked for " + fixture.FileSystem.LargestReadCount + " bytes, above maxread.");

            READ4res tail = await ReadAsync(fixture, 0x4F400003, 2UL * MaximumIoSize, (uint)MaximumIoSize, cancellationToken).ConfigureAwait(false);
            Require(
                tail.status == nfsstat4.NFS4_OK && tail.resok4?.data?.Length == BigFileLength - (2 * MaximumIoSize) && tail.resok4.eof,
                "A normal READ after the oversized one must still be served and reach eof.");
        }

        private static async Task WriteAboveMaxwriteAsync(CancellationToken cancellationToken)
        {
            HardeningIoV40Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);
            ConfirmedOpenStateContext open = await NfsV40SuiteSetupSupport.CreateConfirmedOpenStateForClientAsync(
                fixture.Service,
                fixture.Docs,
                "hardening-io-v40-client",
                new byte[] { 41, 42, 43, 44, 45, 46, 47, 48 },
                "hardening-io-owner",
                0x4F400100,
                cancellationToken).ConfigureAwait(false);
            byte[] data = CreatePattern(BigFileLength);
            COMPOUND4res write = await SendAsync(
                fixture,
                0x4F400110,
                cancellationToken,
                CreatePutFileHandleArgop(fixture.Notes),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_WRITE,
                    opwrite = CreateWriteArguments(open.ConfirmedOpenStateId, 0UL, stable_how4.FILE_SYNC4, data),
                }).ConfigureAwait(false);
            WRITE4res? writeResult = write.resarray?[1].opwrite;
            Require(
                write.status == nfsstat4.NFS4_OK && writeResult?.resok4?.count?.Value == MaximumIoSize,
                "WRITE of " + data.Length + " bytes must write maxwrite bytes and report count " + MaximumIoSize + "; got " + write.status + " count "
                    + (writeResult?.resok4?.count?.Value.ToString(CultureInfo.InvariantCulture) ?? "none") + ".");
            Require(fixture.FileSystem.LargestWriteLength <= MaximumIoSize, "The host was given " + fixture.FileSystem.LargestWriteLength + " bytes to write, above maxwrite.");

            COMPOUND4res readBack = await SendAsync(
                fixture,
                0x4F400111,
                cancellationToken,
                CreatePutFileHandleArgop(fixture.Notes),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args
                    {
                        stateid = open.ConfirmedOpenStateId,
                        offset = new offset4 { Value = 0UL },
                        count = new count4 { Value = (uint)MaximumIoSize },
                    },
                }).ConfigureAwait(false);
            byte[]? readData = readBack.resarray?[1].opread?.resok4?.data;
            Require(
                readBack.status == nfsstat4.NFS4_OK && readData is not null && readData.AsSpan().SequenceEqual(data.AsSpan(0, MaximumIoSize)),
                "The file must hold exactly the first maxwrite bytes of the WRITE.");
        }

        private static async Task ReadDirectoryBoundsAsync(CancellationToken cancellationToken)
        {
            HardeningIoV40Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            int pages = 0;
            uint xid = 0x4F400200;
            while (true)
            {
                pages++;
                Require(pages <= DirectoryEntryCount, "READDIR paging did not finish.");
                READDIR4res result = await ReadDirectoryAsync(fixture, xid++, cookie, verifier, 800U, cancellationToken).ConfigureAwait(false);
                Require(result.status == nfsstat4.NFS4_OK, "READDIR with maxcount 800 must succeed; got " + result.status + ".");
                int length = Measure(result);
                Require(length <= 800, "READDIR4res of " + length + " bytes exceeds maxcount 800.");
                entry4? entry = result.resok4!.reply!.entries;
                int count = 0;
                while (entry is not null)
                {
                    count++;
                    string name = ReadUtf8(entry.name?.Value);
                    Require(names.Add(name), "READDIR returned '" + name + "' twice.");
                    cookie = entry.cookie!.Value;
                    entry = entry.nextentry;
                }

                verifier = result.resok4.cookieverf!.Value!;
                if (result.resok4.reply.eof)
                {
                    break;
                }

                Require(count > 0, "A READDIR page that is not eof must carry at least one entry.");
            }

            Require(names.Count == DirectoryEntryCount, "READDIR paging must return every entry exactly once; got " + names.Count + ".");
            Require(pages > 1, "maxcount 800 must split the directory into several pages.");

            READDIR4res huge = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], uint.MaxValue, cancellationToken).ConfigureAwait(false);
            Require(
                huge.status == nfsstat4.NFS4_OK && Measure(huge) <= MaximumIoSize && !huge.resok4!.reply!.eof,
                "READDIR with maxcount 0xFFFFFFFF must be held to MaximumIoSize; got " + Measure(huge) + " bytes.");

            READDIR4res tiny = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], 30U, cancellationToken).ConfigureAwait(false);
            Require(tiny.status == nfsstat4.NFS4ERR_TOOSMALL, "READDIR with maxcount 30 must be NFS4ERR_TOOSMALL; got " + tiny.status + ".");

            READDIR4res after = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], 4096U, cancellationToken).ConfigureAwait(false);
            Require(after.status == nfsstat4.NFS4_OK, "READDIR after NFS4ERR_TOOSMALL must still be served.");
        }

        private static async Task ReadDirectorySizeFuzzAsync(CancellationToken cancellationToken)
        {
            HardeningIoV40Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);
            const string Target = "HardeningIoLimitSuites.V40ReadDirSizeFuzz";
            Random random = FuzzSettings.CreateRandom(Target);
            int iterations = FuzzSettings.Iterations;
            READDIR4res first = await ReadDirectoryAsync(fixture, 0x4F500000, 0UL, new byte[8], 4096U, cancellationToken).ConfigureAwait(false);
            byte[] verifier = first.resok4!.cookieverf!.Value!;
            uint xid = 0x4F500001;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string context = " (seed " + FuzzSettings.Seed.ToString(CultureInfo.InvariantCulture) + ", target " + Target + ", iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ")";
                ulong cookie = random.Next(4) == 0 ? 0UL : (ulong)random.Next(3, DirectoryEntryCount + 4);
                uint maxcount = random.Next(4) switch
                {
                    0 => (uint)random.Next(0, 128),
                    1 => (uint)random.Next(128, 2048),
                    2 => (uint)random.Next(2048, 8192),
                    _ => random.Next(2) == 0 ? uint.MaxValue : (uint)random.Next(8192, int.MaxValue),
                };
                READDIR4res result = await ReadDirectoryAsync(fixture, xid++, cookie, cookie == 0UL ? new byte[8] : verifier, maxcount, cancellationToken).ConfigureAwait(false);
                long budget = Math.Min(maxcount, (uint)MaximumIoSize);
                if (result.status == nfsstat4.NFS4_OK)
                {
                    Require(Measure(result) <= budget, "READDIR4res of " + Measure(result) + " bytes exceeds maxcount " + maxcount + context + ".");
                    Require(result.resok4!.reply!.eof || result.resok4.reply.entries is not null, "READDIR page without entries and without eof" + context + ".");
                }
                else
                {
                    Require(
                        result.status == nfsstat4.NFS4ERR_TOOSMALL || result.status == nfsstat4.NFS4ERR_BAD_COOKIE,
                        "Unexpected READDIR status " + result.status + context + ".");
                    Require(result.status != nfsstat4.NFS4ERR_TOOSMALL || budget < 1024, "NFS4ERR_TOOSMALL for maxcount " + maxcount + ", which holds an entry" + context + ".");
                }
            }
        }

        private static int Measure(READDIR4res result)
        {
            // RFC 7530 16.24.4: maxcount is "all of the data being returned within the READDIR4resok structure",
            // so the nfsstat4 in front of it is not counted.
            XdrWriter writer = new XdrWriter();
            if (result.resok4 is null)
            {
                result.WriteTo(writer);
            }
            else
            {
                result.resok4.WriteTo(writer);
            }

            return writer.ToArray().Length;
        }

        private static async Task<READ4res> ReadAsync(HardeningIoV40Fixture fixture, uint xid, ulong offset, uint count, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                fixture,
                xid,
                cancellationToken,
                CreatePutFileHandleArgop(fixture.BigFile),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args
                    {
                        stateid = CreateAnonymousStateId(),
                        offset = new offset4 { Value = offset },
                        count = new count4 { Value = count },
                    },
                }).ConfigureAwait(false);
            return result.resarray?[1].opread ?? new READ4res { status = result.status };
        }

        private static async Task<READDIR4res> ReadDirectoryAsync(HardeningIoV40Fixture fixture, uint xid, ulong cookie, byte[] verifier, uint maxcount, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                fixture,
                xid,
                cancellationToken,
                CreatePutFileHandleArgop(fixture.List),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READDIR,
                    opreaddir = CreateReadDirectoryArguments(cookie, verifier, maxcount),
                }).ConfigureAwait(false);
            return result.resarray?[1].opreaddir ?? new READDIR4res { status = result.status };
        }

        private static async Task<COMPOUND4res> SendAsync(HardeningIoV40Fixture fixture, uint xid, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return ReadCompoundReply(
                await fixture.Service.DispatchAsync(
                    CreateCompoundCall(xid, "hardening-io", 0U, operations),
                    cancellationToken).ConfigureAwait(false));
        }

        private static byte[] CreatePattern(int length)
        {
            byte[] data = new byte[length];
            for (int index = 0; index < length; index++)
            {
                data[index] = (byte)((index * 17) + 3);
            }

            return data;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
