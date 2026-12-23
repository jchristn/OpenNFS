namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV3FoundationSuiteSupport;

    /// <summary>
    /// NFSv3 READ, WRITE, READDIR and READDIRPLUS held to the advertised transfer maximum and to the client's count
    /// (RFC 1813 Sections 3.3.6, 3.3.7, 3.3.16, 3.3.17, 3.3.19).
    /// </summary>
    internal static class HardeningIoLimitV3Cases
    {
        internal const int MaximumIoSize = 4096;

        private const int DirectoryEntryCount = 200;
        private const int BigFileLength = 10000;
        private const string DirectoryPath = @"C:\d";
        private const string BigFilePath = @"C:\d\big.bin";
        private const string WriteFilePath = @"C:\d\w.bin";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                HardeningIoLimitSuites.Case(
                    "V3ReadAboveRtmaxIsShortRead",
                    "RFC 1813 3.3.6 and 3.3.19: FSINFO advertises MaximumIoSize as rtmax and wtmax; a READ count of 0xFFFFFFFF returns at most rtmax bytes, the host is never asked for more, and the next READ is served",
                    ReadAboveRtmaxAsync),
                HardeningIoLimitSuites.Case(
                    "V3WriteAboveWtmaxWritesPrefix",
                    "RFC 1813 3.3.7: a WRITE carrying more than wtmax writes wtmax bytes and reports that count; the host never sees more and the file holds exactly the prefix",
                    WriteAboveWtmaxAsync),
                HardeningIoLimitSuites.Case(
                    "V3ReadDirReplyNeverExceedsCount",
                    "RFC 1813 3.3.16: every READDIR reply fits in count (and in MaximumIoSize for a huge count), paging returns every entry once, and a count too small for one entry is NFS3ERR_TOOSMALL",
                    ReadDirectoryBoundsAsync),
                HardeningIoLimitSuites.Case(
                    "V3ReadDirPlusReplyNeverExceedsMaxcountOrDircount",
                    "RFC 1813 3.3.17: every READDIRPLUS reply fits in maxcount, its directory information fits in dircount, paging returns every entry once, and a too small budget is NFS3ERR_TOOSMALL",
                    ReadDirectoryPlusBoundsAsync),
                HardeningIoLimitSuites.Case(
                    "V3ReadDirSizeFuzz",
                    "Fuzz: random cookie, count, dircount and maxcount for READDIR and READDIRPLUS never give a reply larger than the budget, and NFS3ERR_TOOSMALL only when one entry cannot fit",
                    ReadDirectorySizeFuzzAsync),
                HardeningIoLimitSuites.Case(
                    "LocalFileSystemReadDoesNotAllocateByCount",
                    "LocalNfsFileSystem.ReadFileAsync with a count of 0xFFFFFFFF on a 10-byte file allocates a buffer sized by the file, not by the count",
                    LocalFileSystemReadAllocationAsync),
            };
        }

        private static async Task<HardeningIoV3Fixture> CreateFixtureAsync(CancellationToken cancellationToken)
        {
            Dictionary<string, NfsPathKind> paths = new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
            {
                { DirectoryPath, NfsPathKind.Directory },
                { BigFilePath, NfsPathKind.File },
                { WriteFilePath, NfsPathKind.File },
            };
            Dictionary<string, byte[]> contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                { BigFilePath, CreatePattern(BigFileLength) },
                { WriteFilePath, Array.Empty<byte>() },
            };
            for (int index = 0; index < DirectoryEntryCount; index++)
            {
                string path = DirectoryPath + @"\entry-" + index.ToString("D3", CultureInfo.InvariantCulture) + ".txt";
                paths.Add(path, NfsPathKind.File);
                contents.Add(path, new byte[] { 1 });
            }

            IoSizeRecordingNfsFileSystem fileSystem = new IoSizeRecordingNfsFileSystem(new DictionaryNfsFileSystem(paths, contents));
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/e", DirectoryPath)
                .WithMaximumIoSize(MaximumIoSize)
                .Build();
            Nfs3ProcedureDispatcher dispatcher = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
            NfsFileHandle directory = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/e", DirectoryPath), cancellationToken).ConfigureAwait(false);
            NfsFileHandle bigFile = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/e", BigFilePath), cancellationToken).ConfigureAwait(false);
            NfsFileHandle writeFile = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/e", WriteFilePath), cancellationToken).ConfigureAwait(false);
            return new HardeningIoV3Fixture(fileSystem, dispatcher, directory, bigFile, writeFile);
        }

        private static async Task ReadAboveRtmaxAsync(CancellationToken cancellationToken)
        {
            HardeningIoV3Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);

            RpcMessageEnvelope fsInfoReply = await fixture.Dispatcher.DispatchAsync(
                CreateCall(
                    0x4F000001,
                    (uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_FSINFO,
                    WritePayload(new FSINFO3args { fsroot = ToWireFileHandle(fixture.Directory) }, static (value, writer) => value.WriteTo(writer))),
                cancellationToken).ConfigureAwait(false);
            FSINFO3res fsInfo = ReadAcceptedSuccessReply(fsInfoReply, FSINFO3res.ReadFrom);
            Require(
                fsInfo.status == nfsstat3.NFS3_OK
                    && fsInfo.resok?.rtmax?.Value == MaximumIoSize
                    && fsInfo.resok.wtmax?.Value == MaximumIoSize
                    && fsInfo.resok.rtpref?.Value <= MaximumIoSize
                    && fsInfo.resok.dtpref?.Value <= MaximumIoSize,
                "FSINFO must advertise rtmax and wtmax equal to MaximumIoSize " + MaximumIoSize + ".");

            READ3res oversized = await ReadAsync(fixture, fixture.BigFile, 0x4F000002, 0UL, uint.MaxValue, cancellationToken).ConfigureAwait(false);
            Require(
                oversized.status == nfsstat3.NFS3_OK
                    && oversized.resok?.data?.Length == MaximumIoSize
                    && oversized.resok.count?.Value?.Value == MaximumIoSize
                    && !oversized.resok.eof,
                "READ with count 0xFFFFFFFF must return exactly rtmax bytes, count rtmax and eof false; got status "
                    + oversized.status + " length " + (oversized.resok?.data?.Length ?? -1) + ".");
            Require(fixture.FileSystem.LargestReadCount <= MaximumIoSize, "The host was asked for " + fixture.FileSystem.LargestReadCount + " bytes, above rtmax.");

            READ3res tail = await ReadAsync(fixture, fixture.BigFile, 0x4F000003, 2UL * MaximumIoSize, (uint)MaximumIoSize, cancellationToken).ConfigureAwait(false);
            Require(
                tail.status == nfsstat3.NFS3_OK
                    && tail.resok?.data?.Length == BigFileLength - (2 * MaximumIoSize)
                    && tail.resok.eof,
                "A normal READ after the oversized one must still be served and reach eof.");
        }

        private static async Task WriteAboveWtmaxAsync(CancellationToken cancellationToken)
        {
            HardeningIoV3Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);
            byte[] data = CreatePattern(BigFileLength);
            RpcMessageEnvelope writeReply = await fixture.Dispatcher.DispatchAsync(
                CreateCall(
                    0x4F000101,
                    (uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_WRITE,
                    WritePayload(
                        new WRITE3args
                        {
                            file = ToWireFileHandle(fixture.WriteFile),
                            offset = new offset3 { Value = Nfs3MetadataResolver.CreateUInt64(0UL) },
                            count = new count3 { Value = Nfs3MetadataResolver.CreateUInt32((uint)data.Length) },
                            stable = stable_how.FILE_SYNC,
                            data = data,
                        },
                        static (value, writer) => value.WriteTo(writer))),
                cancellationToken).ConfigureAwait(false);
            WRITE3res write = ReadAcceptedSuccessReply(writeReply, WRITE3res.ReadFrom);
            Require(
                write.status == nfsstat3.NFS3_OK && write.resok?.count?.Value?.Value == MaximumIoSize,
                "WRITE of " + data.Length + " bytes must write wtmax bytes and report count " + MaximumIoSize + "; got status "
                    + write.status + " count " + (write.resok?.count?.Value?.Value.ToString(CultureInfo.InvariantCulture) ?? "none") + ".");
            Require(fixture.FileSystem.LargestWriteLength <= MaximumIoSize, "The host was given " + fixture.FileSystem.LargestWriteLength + " bytes to write, above wtmax.");

            READ3res readBack = await ReadAsync(fixture, fixture.WriteFile, 0x4F000102, 0UL, (uint)MaximumIoSize, cancellationToken).ConfigureAwait(false);
            Require(
                readBack.status == nfsstat3.NFS3_OK
                    && readBack.resok?.data is not null
                    && readBack.resok.data.AsSpan().SequenceEqual(data.AsSpan(0, MaximumIoSize))
                    && readBack.resok.eof,
                "The file must hold exactly the first wtmax bytes of the WRITE.");
        }

        private static async Task ReadDirectoryBoundsAsync(CancellationToken cancellationToken)
        {
            HardeningIoV3Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);

            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            int pages = 0;
            uint xid = 0x4F000200;
            while (true)
            {
                pages++;
                Require(pages <= DirectoryEntryCount, "READDIR paging did not finish.");
                HardeningReadDirectoryOutcome outcome = await ReadDirectoryAsync(fixture, xid++, cookie, verifier, 600U, cancellationToken).ConfigureAwait(false);
                Require(outcome.Result.status == nfsstat3.NFS3_OK, "READDIR with count 600 must succeed; got " + outcome.Result.status + ".");
                Require(outcome.PayloadLength <= 600, "READDIR reply of " + outcome.PayloadLength + " bytes exceeds count 600.");
                IReadOnlyList<entry3> entries = FlattenEntryList(outcome.Result.resok!.reply!.entries);
                for (int index = 0; index < entries.Count; index++)
                {
                    Require(names.Add(entries[index].name!.Value!), "READDIR returned '" + entries[index].name!.Value + "' twice.");
                    cookie = entries[index].cookie!.Value!.Value;
                }

                verifier = outcome.Result.resok.cookieverf!.Value!;
                if (outcome.Result.resok.reply.eof)
                {
                    break;
                }

                Require(entries.Count > 0, "A READDIR page that is not eof must carry at least one entry.");
            }

            Require(names.Count == DirectoryEntryCount + 2, "READDIR paging must return every entry exactly once; got " + names.Count + ".");
            Require(pages > 1, "Count 600 must split the directory into several pages.");

            HardeningReadDirectoryOutcome huge = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], uint.MaxValue, cancellationToken).ConfigureAwait(false);
            Require(
                huge.Result.status == nfsstat3.NFS3_OK && huge.PayloadLength <= MaximumIoSize && !huge.Result.resok!.reply!.eof,
                "READDIR with count 0xFFFFFFFF must be held to MaximumIoSize; got " + huge.PayloadLength + " bytes.");

            HardeningReadDirectoryOutcome tiny = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], 120U, cancellationToken).ConfigureAwait(false);
            Require(tiny.Result.status == nfsstat3.NFS3ERR_TOOSMALL, "READDIR with count 120 (no room for one entry) must be NFS3ERR_TOOSMALL; got " + tiny.Result.status + ".");

            HardeningReadDirectoryOutcome after = await ReadDirectoryAsync(fixture, xid++, 0UL, new byte[8], 4096U, cancellationToken).ConfigureAwait(false);
            Require(after.Result.status == nfsstat3.NFS3_OK, "READDIR after NFS3ERR_TOOSMALL must still be served.");
        }

        private static async Task ReadDirectoryPlusBoundsAsync(CancellationToken cancellationToken)
        {
            HardeningIoV3Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);

            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            int pages = 0;
            uint xid = 0x4F000300;
            while (true)
            {
                pages++;
                Require(pages <= DirectoryEntryCount * 2, "READDIRPLUS paging did not finish.");
                HardeningReadDirectoryPlusOutcome outcome = await ReadDirectoryPlusAsync(fixture, xid++, cookie, verifier, 200U, 1500U, cancellationToken).ConfigureAwait(false);
                Require(outcome.Result.status == nfsstat3.NFS3_OK, "READDIRPLUS with dircount 200 maxcount 1500 must succeed; got " + outcome.Result.status + ".");
                Require(outcome.PayloadLength <= 1500, "READDIRPLUS reply of " + outcome.PayloadLength + " bytes exceeds maxcount 1500.");
                IReadOnlyList<entryplus3> entries = FlattenEntryPlusList(outcome.Result.resok!.reply!.entries);
                Require(MeasureDirectoryInformation(entries, outcome.Result.resok.reply.eof) <= 200, "READDIRPLUS directory information exceeds dircount 200.");
                for (int index = 0; index < entries.Count; index++)
                {
                    Require(names.Add(entries[index].name!.Value!), "READDIRPLUS returned '" + entries[index].name!.Value + "' twice.");
                    cookie = entries[index].cookie!.Value!.Value;
                }

                verifier = outcome.Result.resok.cookieverf!.Value!;
                if (outcome.Result.resok.reply.eof)
                {
                    break;
                }

                Require(entries.Count > 0, "A READDIRPLUS page that is not eof must carry at least one entry.");
            }

            Require(names.Count == DirectoryEntryCount + 2, "READDIRPLUS paging must return every entry exactly once; got " + names.Count + ".");

            HardeningReadDirectoryPlusOutcome huge = await ReadDirectoryPlusAsync(fixture, xid++, 0UL, new byte[8], uint.MaxValue, uint.MaxValue, cancellationToken).ConfigureAwait(false);
            Require(
                huge.Result.status == nfsstat3.NFS3_OK && huge.PayloadLength <= MaximumIoSize,
                "READDIRPLUS with maxcount 0xFFFFFFFF must be held to MaximumIoSize; got " + huge.PayloadLength + " bytes.");

            HardeningReadDirectoryPlusOutcome tinyMax = await ReadDirectoryPlusAsync(fixture, xid++, 0UL, new byte[8], 4096U, 150U, cancellationToken).ConfigureAwait(false);
            Require(tinyMax.Result.status == nfsstat3.NFS3ERR_TOOSMALL, "READDIRPLUS with maxcount 150 must be NFS3ERR_TOOSMALL; got " + tinyMax.Result.status + ".");

            HardeningReadDirectoryPlusOutcome tinyDir = await ReadDirectoryPlusAsync(fixture, xid++, 0UL, new byte[8], 12U, 4096U, cancellationToken).ConfigureAwait(false);
            Require(tinyDir.Result.status == nfsstat3.NFS3ERR_TOOSMALL, "READDIRPLUS with dircount 12 must be NFS3ERR_TOOSMALL; got " + tinyDir.Result.status + ".");

            HardeningReadDirectoryPlusOutcome after = await ReadDirectoryPlusAsync(fixture, xid++, 0UL, new byte[8], 4096U, 4096U, cancellationToken).ConfigureAwait(false);
            Require(after.Result.status == nfsstat3.NFS3_OK, "READDIRPLUS after NFS3ERR_TOOSMALL must still be served.");
        }

        private static async Task ReadDirectorySizeFuzzAsync(CancellationToken cancellationToken)
        {
            HardeningIoV3Fixture fixture = await CreateFixtureAsync(cancellationToken).ConfigureAwait(false);
            const string Target = "HardeningIoLimitSuites.V3ReadDirSizeFuzz";
            Random random = FuzzSettings.CreateRandom(Target);
            int iterations = FuzzSettings.Iterations;
            HardeningReadDirectoryOutcome first = await ReadDirectoryAsync(fixture, 0x4F100000, 0UL, new byte[8], 4096U, cancellationToken).ConfigureAwait(false);
            byte[] verifier = first.Result.resok!.cookieverf!.Value!;
            uint xid = 0x4F100001;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string context = " (seed " + FuzzSettings.Seed.ToString(CultureInfo.InvariantCulture) + ", target " + Target + ", iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ")";
                ulong cookie = random.Next(4) == 0 ? 0UL : (ulong)random.Next(0, DirectoryEntryCount + 3);
                uint count = NextBudget(random);
                if (random.Next(2) == 0)
                {
                    HardeningReadDirectoryOutcome outcome = await ReadDirectoryAsync(fixture, xid++, cookie, cookie == 0UL ? new byte[8] : verifier, count, cancellationToken).ConfigureAwait(false);
                    long budget = Math.Min(count, (uint)MaximumIoSize);
                    if (outcome.Result.status == nfsstat3.NFS3_OK)
                    {
                        Require(outcome.PayloadLength <= budget, "READDIR reply of " + outcome.PayloadLength + " bytes exceeds count " + count + context + ".");
                        Require(
                            outcome.Result.resok!.reply!.eof || FlattenEntryList(outcome.Result.resok.reply.entries).Count > 0,
                            "READDIR page without entries and without eof" + context + ".");
                    }
                    else
                    {
                        Require(
                            outcome.Result.status == nfsstat3.NFS3ERR_TOOSMALL || outcome.Result.status == nfsstat3.NFS3ERR_BAD_COOKIE,
                            "Unexpected READDIR status " + outcome.Result.status + context + ".");
                        Require(outcome.Result.status != nfsstat3.NFS3ERR_TOOSMALL || budget < 512, "NFS3ERR_TOOSMALL for count " + count + ", which holds an entry" + context + ".");
                    }
                }
                else
                {
                    uint dircount = NextBudget(random);
                    HardeningReadDirectoryPlusOutcome outcome = await ReadDirectoryPlusAsync(fixture, xid++, cookie, cookie == 0UL ? new byte[8] : verifier, dircount, count, cancellationToken).ConfigureAwait(false);
                    long budget = Math.Min(count, (uint)MaximumIoSize);
                    if (outcome.Result.status == nfsstat3.NFS3_OK)
                    {
                        IReadOnlyList<entryplus3> entries = FlattenEntryPlusList(outcome.Result.resok!.reply!.entries);
                        Require(outcome.PayloadLength <= budget, "READDIRPLUS reply of " + outcome.PayloadLength + " bytes exceeds maxcount " + count + context + ".");
                        Require(MeasureDirectoryInformation(entries, outcome.Result.resok.reply.eof) <= dircount, "READDIRPLUS directory information exceeds dircount " + dircount + context + ".");
                        Require(outcome.Result.resok.reply.eof || entries.Count > 0, "READDIRPLUS page without entries and without eof" + context + ".");
                    }
                    else
                    {
                        Require(
                            outcome.Result.status == nfsstat3.NFS3ERR_TOOSMALL || outcome.Result.status == nfsstat3.NFS3ERR_BAD_COOKIE,
                            "Unexpected READDIRPLUS status " + outcome.Result.status + context + ".");
                        Require(
                            outcome.Result.status != nfsstat3.NFS3ERR_TOOSMALL || budget < 1024 || dircount < 64,
                            "NFS3ERR_TOOSMALL for dircount " + dircount + " maxcount " + count + ", which hold an entry" + context + ".");
                    }
                }
            }
        }

        private static async Task LocalFileSystemReadAllocationAsync(CancellationToken cancellationToken)
        {
            string path = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningIo." + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                await File.WriteAllBytesAsync(path, CreatePattern(10), cancellationToken).ConfigureAwait(false);
                LocalNfsFileSystem fileSystem = new LocalNfsFileSystem();
                long before = GC.GetTotalAllocatedBytes(precise: true);
                NfsReadFileResponse response = await fileSystem.ReadFileAsync(new NfsReadFileRequest(path, 0UL, uint.MaxValue, cancellationToken)).ConfigureAwait(false);
                long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
                Require(response.Found && response.Data.Length == 10 && response.EndOfFile, "The local read must return the 10 bytes of the file and eof.");
                Require(allocated < 64L * 1024L * 1024L, "Reading 10 bytes with count 0xFFFFFFFF allocated " + allocated + " bytes.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static uint NextBudget(Random random)
        {
            switch (random.Next(4))
            {
                case 0:
                    return (uint)random.Next(0, 256);
                case 1:
                    return (uint)random.Next(256, 2048);
                case 2:
                    return (uint)random.Next(2048, 8192);
                default:
                    return random.Next(2) == 0 ? uint.MaxValue : (uint)random.Next(8192, int.MaxValue);
            }
        }

        private static long MeasureDirectoryInformation(IReadOnlyList<entryplus3> entries, bool eof)
        {
            List<entry3> plain = new List<entry3>();
            for (int index = 0; index < entries.Count; index++)
            {
                plain.Add(new entry3 { fileid = entries[index].fileid, name = entries[index].name, cookie = entries[index].cookie });
            }

            return Nfs3DirectoryListingSupport.MeasureDirectoryInformationLength(
                new dirlist3 { entries = Nfs3DirectoryListingSupport.BuildEntryList(plain), eof = eof });
        }

        private static async Task<READ3res> ReadAsync(HardeningIoV3Fixture fixture, NfsFileHandle file, uint xid, ulong offset, uint count, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await fixture.Dispatcher.DispatchAsync(
                CreateCall(
                    xid,
                    (uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READ,
                    WritePayload(
                        new READ3args
                        {
                            file = ToWireFileHandle(file),
                            offset = new offset3 { Value = Nfs3MetadataResolver.CreateUInt64(offset) },
                            count = new count3 { Value = Nfs3MetadataResolver.CreateUInt32(count) },
                        },
                        static (value, writer) => value.WriteTo(writer))),
                cancellationToken).ConfigureAwait(false);
            return ReadAcceptedSuccessReply(reply, READ3res.ReadFrom);
        }

        private static async Task<HardeningReadDirectoryOutcome> ReadDirectoryAsync(HardeningIoV3Fixture fixture, uint xid, ulong cookie, byte[] verifier, uint count, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await fixture.Dispatcher.DispatchAsync(
                CreateCall(
                    xid,
                    (uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READDIR,
                    WritePayload(
                        new READDIR3args
                        {
                            dir = ToWireFileHandle(fixture.Directory),
                            cookie = new cookie3 { Value = Nfs3MetadataResolver.CreateUInt64(cookie) },
                            cookieverf = new cookieverf3 { Value = verifier },
                            count = new count3 { Value = Nfs3MetadataResolver.CreateUInt32(count) },
                        },
                        static (value, writer) => value.WriteTo(writer))),
                cancellationToken).ConfigureAwait(false);
            return new HardeningReadDirectoryOutcome(ReadAcceptedSuccessReply(reply, READDIR3res.ReadFrom), reply.ProcedurePayload.Length);
        }

        private static async Task<HardeningReadDirectoryPlusOutcome> ReadDirectoryPlusAsync(HardeningIoV3Fixture fixture, uint xid, ulong cookie, byte[] verifier, uint dircount, uint maxcount, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await fixture.Dispatcher.DispatchAsync(
                CreateCall(
                    xid,
                    (uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READDIRPLUS,
                    WritePayload(
                        new READDIRPLUS3args
                        {
                            dir = ToWireFileHandle(fixture.Directory),
                            cookie = new cookie3 { Value = Nfs3MetadataResolver.CreateUInt64(cookie) },
                            cookieverf = new cookieverf3 { Value = verifier },
                            dircount = new count3 { Value = Nfs3MetadataResolver.CreateUInt32(dircount) },
                            maxcount = new count3 { Value = Nfs3MetadataResolver.CreateUInt32(maxcount) },
                        },
                        static (value, writer) => value.WriteTo(writer))),
                cancellationToken).ConfigureAwait(false);
            return new HardeningReadDirectoryPlusOutcome(ReadAcceptedSuccessReply(reply, READDIRPLUS3res.ReadFrom), reply.ProcedurePayload.Length);
        }

        private static byte[] CreatePattern(int length)
        {
            byte[] data = new byte[length];
            for (int index = 0; index < length; index++)
            {
                data[index] = (byte)((index * 31) + 7);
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
