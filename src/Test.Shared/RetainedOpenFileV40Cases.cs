namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV40SuiteSupport;

    /// <summary>
    /// NFSv4.0: a file a client holds open continues to exist until its last CLOSE (RFC 7530 sections 16.16 and 16.17),
    /// and the server must not make the filehandle of an object that still exists stale (section 4.2.3). After a RENAME
    /// replaces the open file, or a REMOVE removes it, READ, WRITE, GETATTR, and CLOSE through its handle and open
    /// stateid succeed; after the CLOSE the handle is NFS4ERR_STALE. A RENAME of an open file keeps its open stateid
    /// valid through the handle.
    /// </summary>
    internal static class RetainedOpenFileV40Cases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const string WindowsSkipReason = "LocalNfsFileSystem keeps removed open files only on Linux and macOS.";
        private const int AttributeWordBits = 32;
        private const uint ReadCount = 4096U;
        private static int _NextXid = 0x72000000;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            string? skipReason = OperatingSystem.IsWindows() ? WindowsSkipReason : null;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40OpenFileReplacedByRenameUsableUntilCloseDurable",
                    displayName: "RFC 7530 16.17, 16.16, 4.2.3 (DurableFileHandleProvider): after RENAME replaces an open file, READ, WRITE, GETATTR and CLOSE through its handle succeed and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: cancellationToken => ReplacedByRenameAsync(RetainedOpenFileProviderKind.Durable, cancellationToken)),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40OpenFileReplacedByRenameUsableUntilClosePersistentMapping",
                    displayName: "RFC 7530 16.17, 16.16, 4.2.3 (PersistentMappingHandleProvider): after RENAME replaces an open file, READ, WRITE, GETATTR and CLOSE through its handle succeed and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: cancellationToken => ReplacedByRenameAsync(RetainedOpenFileProviderKind.PersistentMapping, cancellationToken)),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40OpenFileRemovedUsableUntilClose",
                    displayName: "RFC 7530 16.16, 4.2.3: after REMOVE of an open file its name is gone, READ, WRITE, GETATTR and CLOSE through its handle succeed, and the handle is NFS4ERR_STALE after CLOSE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: skipReason,
                    executeAsync: RemovedAsync),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40OpenStateFollowsRename",
                    displayName: "RFC 7530 16.24, 4.2.2: after RENAME of an open file, READ, WRITE and CLOSE with its open stateid through its persistent handle succeed",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: StateFollowsRenameAsync),
            };
        }

        private static async Task ReplacedByRenameAsync(RetainedOpenFileProviderKind kind, CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(kind);
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            RetainedOpenFileV40Open opened = await OpenAsync(service, "retained-40-rename-" + kind, cancellationToken).ConfigureAwait(false);
            ulong fileIdBefore = await ReadFileIdAsync(service, opened.Handle, cancellationToken).ConfigureAwait(false);

            ExpectOk(
                await SendAsync(
                    service,
                    cancellationToken,
                    Simple(nfs_opnum4.OP_PUTROOTFH),
                    Simple(nfs_opnum4.OP_SAVEFH),
                    Simple(nfs_opnum4.OP_PUTROOTFH),
                    Rename(RetainedOpenFileFixture.ReplacementFileName, RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false),
                "RENAME of another file over the open file");
            Expect(File.ReadAllText(fixture.OpenFilePath) == RetainedOpenFileFixture.ReplacementContent, "The open file's name must now hold the replacement file.");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The replaced open file must be kept, got " + fixture.FileSystem.RetainedFileCount + " kept files.");

            await ExpectUsableAsync(service, fixture, opened, fileIdBefore, cancellationToken).ConfigureAwait(false);

            COMPOUND4res lookup = await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Lookup(RetainedOpenFileFixture.OpenFileName), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(lookup, "LOOKUP of the replaced name");
            byte[] newHandle = lookup.resarray![2].opgetfh!.resok4!.@object!.Value!;
            Expect(!newHandle.AsSpan().SequenceEqual(opened.Handle), "The file that took the name must have its own handle.");
            Expect(await ReadTextAsync(service, newHandle, CreateAnonymousStateId(), cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.ReplacementContent, "The new handle must read the replacement file.");

            await CloseAndExpectStaleAsync(service, fixture, opened, cancellationToken).ConfigureAwait(false);
            Expect(await ReadTextAsync(service, newHandle, CreateAnonymousStateId(), cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.ReplacementContent, "The replacement file must be unaffected by the CLOSE.");
        }

        private static async Task RemovedAsync(CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(RetainedOpenFileProviderKind.Durable);
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            RetainedOpenFileV40Open opened = await OpenAsync(service, "retained-40-remove", cancellationToken).ConfigureAwait(false);
            ulong fileIdBefore = await ReadFileIdAsync(service, opened.Handle, cancellationToken).ConfigureAwait(false);

            ExpectOk(await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Remove(RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false), "REMOVE of the open file");
            Expect(!File.Exists(fixture.OpenFilePath), "REMOVE must remove the open file's name.");
            COMPOUND4res lookup = await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), Lookup(RetainedOpenFileFixture.OpenFileName)).ConfigureAwait(false);
            Expect(lookup.status == nfsstat4.NFS4ERR_NOENT, "LOOKUP of the removed name must be NFS4ERR_NOENT, got " + lookup.status + ".");

            await ExpectUsableAsync(service, fixture, opened, fileIdBefore, cancellationToken).ConfigureAwait(false);
            await CloseAndExpectStaleAsync(service, fixture, opened, cancellationToken).ConfigureAwait(false);
        }

        private static async Task StateFollowsRenameAsync(CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(RetainedOpenFileProviderKind.Durable);
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            RetainedOpenFileV40Open opened = await OpenAsync(service, "retained-40-follow", cancellationToken).ConfigureAwait(false);
            ExpectOk(
                await SendAsync(
                    service,
                    cancellationToken,
                    Simple(nfs_opnum4.OP_PUTROOTFH),
                    Simple(nfs_opnum4.OP_SAVEFH),
                    Simple(nfs_opnum4.OP_PUTROOTFH),
                    Rename(RetainedOpenFileFixture.OpenFileName, RetainedOpenFileFixture.RenamedFileName)).ConfigureAwait(false),
                "RENAME of the open file");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "A renamed file is not removed and must not be kept aside.");
            Expect(await ReadTextAsync(service, opened.Handle, opened.StateId, cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.OriginalContent, "READ with the open stateid after the rename must read the file.");
            ExpectOk(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Write(opened.StateId, RetainedOpenFileFixture.OverwrittenPrefix)).ConfigureAwait(false), "WRITE with the open stateid after the rename");
            Expect(File.ReadAllText(Path.Combine(fixture.ExportDirectory, RetainedOpenFileFixture.RenamedFileName)).StartsWith(RetainedOpenFileFixture.OverwrittenPrefix, StringComparison.Ordinal), "The WRITE must reach the renamed file.");
            ExpectOk(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Close(opened)).ConfigureAwait(false), "CLOSE after the rename");
            ExpectOk(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false), "PUTFH of the renamed file's handle after CLOSE");
        }

        private static async Task ExpectUsableAsync(Nfs40CompoundService service, RetainedOpenFileFixture fixture, RetainedOpenFileV40Open opened, ulong fileIdBefore, CancellationToken cancellationToken)
        {
            Expect(await ReadTextAsync(service, opened.Handle, opened.StateId, cancellationToken).ConfigureAwait(false) == RetainedOpenFileFixture.OriginalContent, "READ through the open file's handle must read its original content.");
            ExpectOk(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Write(opened.StateId, RetainedOpenFileFixture.OverwrittenPrefix)).ConfigureAwait(false), "WRITE through the open file's handle");
            string expected = RetainedOpenFileFixture.OverwrittenPrefix + RetainedOpenFileFixture.OriginalContent.Substring(RetainedOpenFileFixture.OverwrittenPrefix.Length);
            Expect(await ReadTextAsync(service, opened.Handle, opened.StateId, cancellationToken).ConfigureAwait(false) == expected, "READ after the WRITE must return the written bytes.");
            Expect(!File.Exists(fixture.OpenFilePath) || File.ReadAllText(fixture.OpenFilePath) == RetainedOpenFileFixture.ReplacementContent, "The WRITE must not reach the file that now has the name.");

            ulong fileIdAfter = await ReadFileIdAsync(service, opened.Handle, cancellationToken).ConfigureAwait(false);
            Expect(fileIdAfter == fileIdBefore, "GETATTR fileid of the kept file must not change; it went from " + fileIdBefore + " to " + fileIdAfter + ".");
            ulong size = await ReadSizeAsync(service, opened.Handle, cancellationToken).ConfigureAwait(false);
            Expect(size == (ulong)RetainedOpenFileFixture.OriginalContent.Length, "GETATTR size of the kept file must be " + RetainedOpenFileFixture.OriginalContent.Length + ", got " + size + ".");
        }

        private static async Task CloseAndExpectStaleAsync(Nfs40CompoundService service, RetainedOpenFileFixture fixture, RetainedOpenFileV40Open opened, CancellationToken cancellationToken)
        {
            ExpectOk(await SendAsync(service, cancellationToken, PutFh(opened.Handle), Close(opened)).ConfigureAwait(false), "CLOSE through the kept file's handle");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "The kept file must be released after its last CLOSE.");
            COMPOUND4res stale = await SendAsync(service, cancellationToken, PutFh(opened.Handle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            Expect(stale.status == nfsstat4.NFS4ERR_STALE, "PUTFH of the kept file's handle after its last CLOSE must be NFS4ERR_STALE, got " + stale.status + ".");
        }

        private static async Task<RetainedOpenFileV40Open> OpenAsync(Nfs40CompoundService service, string clientName, CancellationToken cancellationToken)
        {
            ClientSessionContext client = await CreateClientSessionAsync(
                service,
                clientName,
                Encoding.UTF8.GetBytes("verifier"),
                (uint)Interlocked.Add(ref _NextXid, 4),
                cancellationToken).ConfigureAwait(false);
            const string Owner = "retained-owner";
            COMPOUND4res open = await SendAsync(
                service,
                cancellationToken,
                Simple(nfs_opnum4.OP_PUTROOTFH),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_OPEN,
                    opopen = CreateOpenExistingArguments(
                        client.ClientId,
                        Owner,
                        1U,
                        (uint)Nfs40Constants.OPEN4_SHARE_ACCESS_BOTH,
                        (uint)Nfs40Constants.OPEN4_SHARE_DENY_NONE,
                        RetainedOpenFileFixture.OpenFileName),
                },
                Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(open, "OPEN of the file");
            OPEN4resok openResult = open.resarray![1].opopen!.resok4!;
            byte[] handle = open.resarray![2].opgetfh!.resok4!.@object!.Value!;
            stateid4 stateId = openResult.stateid!;
            uint nextSequence = 2U;
            if ((openResult.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) != 0)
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
                ExpectOk(confirm, "OPEN_CONFIRM");
                stateId = confirm.resarray![1].opopen_confirm!.resok4!.open_stateid!;
                nextSequence++;
            }

            return new RetainedOpenFileV40Open(handle, stateId, nextSequence);
        }

        private static async Task<string> ReadTextAsync(Nfs40CompoundService service, byte[] handle, stateid4 stateId, CancellationToken cancellationToken)
        {
            COMPOUND4res read = await SendAsync(
                service,
                cancellationToken,
                PutFh(handle),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args { stateid = stateId, offset = new offset4 { Value = 0UL }, count = new count4 { Value = ReadCount } },
                }).ConfigureAwait(false);
            ExpectOk(read, "READ");
            return Encoding.UTF8.GetString(read.resarray![1].opread!.resok4!.data!);
        }

        private static async Task<ulong> ReadFileIdAsync(Nfs40CompoundService service, byte[] handle, CancellationToken cancellationToken)
        {
            return await ReadUInt64AttributeAsync(service, handle, (uint)Nfs40Constants.FATTR4_FILEID, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<ulong> ReadSizeAsync(Nfs40CompoundService service, byte[] handle, CancellationToken cancellationToken)
        {
            return await ReadUInt64AttributeAsync(service, handle, (uint)Nfs40Constants.FATTR4_SIZE, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<ulong> ReadUInt64AttributeAsync(Nfs40CompoundService service, byte[] handle, uint attribute, CancellationToken cancellationToken)
        {
            uint[] words = new uint[(attribute / AttributeWordBits) + 1];
            words[attribute / AttributeWordBits] = 1U << (int)(attribute % AttributeWordBits);
            nfs_argop4 getAttr = new nfs_argop4
            {
                argop = nfs_opnum4.OP_GETATTR,
                opgetattr = new GETATTR4args { attr_request = new bitmap4 { Value = words } },
            };
            COMPOUND4res result = await SendAsync(service, cancellationToken, PutFh(handle), getAttr).ConfigureAwait(false);
            ExpectOk(result, "GETATTR " + attribute);
            return BinaryPrimitives.ReadUInt64BigEndian(result.resarray![1].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
        }

        private static async Task<COMPOUND4res> SendAsync(Nfs40CompoundService service, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return ReadCompoundReply(
                await service.DispatchAsync(
                    CreateCompoundCall((uint)Interlocked.Increment(ref _NextXid), "retained-open-file", 0U, operations),
                    cancellationToken).ConfigureAwait(false));
        }

        private static nfs_argop4 Close(RetainedOpenFileV40Open opened)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CLOSE,
                opclose = new CLOSE4args { seqid = CreateSequenceId(opened.NextSequence), open_stateid = opened.StateId },
            };
        }

        private static nfs_argop4 Write(stateid4 stateId, string text)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_WRITE, opwrite = CreateWriteArguments(stateId, 0UL, stable_how4.FILE_SYNC4, Encoding.UTF8.GetBytes(text)) };
        }

        private static nfs_argop4 Simple(nfs_opnum4 operation)
        {
            return new nfs_argop4 { argop = operation };
        }

        private static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        private static nfs_argop4 Lookup(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = CreatePathComponent(name) } };
        }

        private static nfs_argop4 Rename(string oldName, string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RENAME, oprename = new RENAME4args { oldname = CreatePathComponent(oldName), newname = CreatePathComponent(newName) } };
        }

        private static nfs_argop4 Remove(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_REMOVE, opremove = new REMOVE4args { target = CreatePathComponent(name) } };
        }

        private static void ExpectOk(COMPOUND4res result, string what)
        {
            Expect(result.status == nfsstat4.NFS4_OK, what + " must succeed, got " + result.status + ".");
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
