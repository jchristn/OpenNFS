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
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsV40SuiteSupport;

    /// <summary>
    /// NFSv4.0 persistent filehandles (RFC 7530 sections 4.2.2 and 4.2.3): with <c>DurableFileHandleProvider</c> a deep-path
    /// handle resolves after a server restart, follows RENAME with the same fileid, is NFS4ERR_STALE after REMOVE, and fh_expire_type is
    /// FH4_PERSISTENT; with the volatile default provider fh_expire_type is FH4_VOLATILE_ANY (RFC 7530 section 5.8.1.3).
    /// </summary>
    internal static class DurableFileHandleV40Cases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const int AttributeWordBits = 32;
        private const int AttributeValueBytes = 4;
        private static int _NextXid = 0x71000000;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40DurableHandleSurvivesRestartRenameAndRemove",
                    displayName: "RFC 7530 4.2.2: an NFSv4.0 deep-path handle resolves after a server restart, keeps naming the file after RENAME and another restart, and is NFS4ERR_STALE after REMOVE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: SurvivesRestartAsync),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs40FhExpireTypeMatchesHandleProvider",
                    displayName: "RFC 7530 5.8.1.3 and 4.2.3: NFSv4.0 fh_expire_type is FH4_PERSISTENT with a durable provider and FH4_VOLATILE_ANY with the default volatile provider",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: FhExpireTypeAsync),
            };
        }

        private static async Task SurvivesRestartAsync(CancellationToken cancellationToken)
        {
            using DurableFileHandleFixture fixture = new DurableFileHandleFixture();
            Nfs40CompoundService service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            COMPOUND4res lookup = await SendAsync(
                service,
                cancellationToken,
                Simple(nfs_opnum4.OP_PUTROOTFH),
                Lookup(DurableFileHandleFixture.FirstDirectory),
                Lookup(DurableFileHandleFixture.SecondDirectory),
                Simple(nfs_opnum4.OP_GETFH),
                Lookup(DurableFileHandleFixture.FileName),
                Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(lookup, "LOOKUP of the deep file");
            byte[] directoryHandle = lookup.resarray![3].opgetfh!.resok4!.@object!.Value!;
            byte[] fileHandle = lookup.resarray![5].opgetfh!.resok4!.@object!.Value!;
            ulong fileIdBefore = await ReadFileIdAsync(service, fileHandle, cancellationToken).ConfigureAwait(false);

            service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            COMPOUND4res afterRestart = await SendAsync(service, cancellationToken, PutFh(fileHandle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(afterRestart, "PUTFH of the deep file handle after a restart");

            COMPOUND4res rename = await SendAsync(
                service,
                cancellationToken,
                PutFh(directoryHandle),
                Simple(nfs_opnum4.OP_SAVEFH),
                PutFh(directoryHandle),
                Rename(DurableFileHandleFixture.FileName, DurableFileHandleFixture.RenamedFileName)).ConfigureAwait(false);
            ExpectOk(rename, "RENAME of the deep file");

            service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            COMPOUND4res afterRename = await SendAsync(service, cancellationToken, PutFh(fileHandle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(afterRename, "PUTFH of the renamed file's handle after another restart");
            COMPOUND4res sameHandle = await SendAsync(service, cancellationToken, PutFh(directoryHandle), Lookup(DurableFileHandleFixture.RenamedFileName), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            ExpectOk(sameHandle, "LOOKUP of the renamed file");
            Expect(sameHandle.resarray![2].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(fileHandle), "LOOKUP of the renamed file must return its original handle.");
            if (!OperatingSystem.IsWindows())
            {
                ulong fileIdAfter = await ReadFileIdAsync(service, fileHandle, cancellationToken).ConfigureAwait(false);
                Expect(fileIdAfter == fileIdBefore, "The fileid must not change across a rename (clients treat a handle whose fileid changes as stale); it went from " + fileIdBefore + " to " + fileIdAfter + ".");
            }

            ExpectOk(await SendAsync(service, cancellationToken, PutFh(directoryHandle), Remove(DurableFileHandleFixture.RenamedFileName)).ConfigureAwait(false), "REMOVE of the renamed file");
            COMPOUND4res stale = await SendAsync(service, cancellationToken, PutFh(fileHandle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            Expect(stale.status == nfsstat4.NFS4ERR_STALE, "PUTFH of a removed file's handle must be NFS4ERR_STALE, got " + stale.status + ".");

            service = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            File.WriteAllText(Path.Combine(fixture.DeepDirectory, DurableFileHandleFixture.RenamedFileName), "a new file");
            stale = await SendAsync(service, cancellationToken, PutFh(fileHandle), Simple(nfs_opnum4.OP_GETFH)).ConfigureAwait(false);
            Expect(stale.status == nfsstat4.NFS4ERR_STALE, "The removed file's handle must stay NFS4ERR_STALE after a restart, also with a new file at its path, got " + stale.status + ".");
        }

        private static async Task FhExpireTypeAsync(CancellationToken cancellationToken)
        {
            using DurableFileHandleFixture fixture = new DurableFileHandleFixture();
            Nfs40CompoundService durable = new Nfs40CompoundService(fixture.CreateServer(LoopbackAddress));
            uint persistent = await ReadExpireTypeAsync(durable, cancellationToken).ConfigureAwait(false);
            Expect(persistent == (uint)Nfs40Constants.FH4_PERSISTENT, "fh_expire_type with DurableFileHandleProvider must be FH4_PERSISTENT, got " + persistent + ".");
            fixture.StopServer();

            OpenNfsServer volatileServer = new OpenNfsServerBuilder()
                .UseLocalFileSystem()
                .AddExport("/", fixture.ExportDirectory)
                .Build();
            uint volatileType = await ReadExpireTypeAsync(new Nfs40CompoundService(volatileServer), cancellationToken).ConfigureAwait(false);
            Expect(volatileType == (uint)Nfs40Constants.FH4_VOLATILE_ANY, "fh_expire_type with the default IntrinsicHandleProvider must be FH4_VOLATILE_ANY, got " + volatileType + ".");
        }

        private static async Task<uint> ReadExpireTypeAsync(Nfs40CompoundService service, CancellationToken cancellationToken)
        {
            uint attribute = (uint)Nfs40Constants.FATTR4_FH_EXPIRE_TYPE;
            nfs_argop4 getAttr = new nfs_argop4
            {
                argop = nfs_opnum4.OP_GETATTR,
                opgetattr = new GETATTR4args { attr_request = new bitmap4 { Value = new[] { 1U << (int)(attribute % AttributeWordBits) } } },
            };
            COMPOUND4res result = await SendAsync(service, cancellationToken, Simple(nfs_opnum4.OP_PUTROOTFH), getAttr).ConfigureAwait(false);
            ExpectOk(result, "GETATTR fh_expire_type");
            byte[] values = result.resarray![1].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!;
            Expect(values.Length == AttributeValueBytes, "fh_expire_type must be one uint32, got " + values.Length + " bytes.");
            return BinaryPrimitives.ReadUInt32BigEndian(values);
        }

        private static async Task<ulong> ReadFileIdAsync(Nfs40CompoundService service, byte[] handle, CancellationToken cancellationToken)
        {
            uint attribute = (uint)Nfs40Constants.FATTR4_FILEID;
            nfs_argop4 getAttr = new nfs_argop4
            {
                argop = nfs_opnum4.OP_GETATTR,
                opgetattr = new GETATTR4args { attr_request = new bitmap4 { Value = new[] { 1U << (int)(attribute % AttributeWordBits) } } },
            };
            COMPOUND4res result = await SendAsync(service, cancellationToken, PutFh(handle), getAttr).ConfigureAwait(false);
            ExpectOk(result, "GETATTR fileid");
            return BinaryPrimitives.ReadUInt64BigEndian(result.resarray![1].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
        }

        private static async Task<COMPOUND4res> SendAsync(Nfs40CompoundService service, CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return ReadCompoundReply(
                await service.DispatchAsync(
                    CreateCompoundCall((uint)Interlocked.Increment(ref _NextXid), "durable-handles", 0U, operations),
                    cancellationToken).ConfigureAwait(false));
        }

        private static nfs_argop4 Simple(nfs_opnum4 operation)
        {
            return new nfs_argop4 { argop = operation };
        }

        private static component4 Component(string name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }

        private static nfs_argop4 PutFh(byte[] handle)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4args { @object = new nfs_fh4 { Value = handle } } };
        }

        private static nfs_argop4 Lookup(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component(name) } };
        }

        private static nfs_argop4 Rename(string oldName, string newName)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_RENAME, oprename = new RENAME4args { oldname = Component(oldName), newname = Component(newName) } };
        }

        private static nfs_argop4 Remove(string name)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_REMOVE, opremove = new REMOVE4args { target = Component(name) } };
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
