namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 persistent filehandles (RFC 8881 sections 4.2.2 and 4.2.3): with <c>DurableFileHandleProvider</c> a deep-path
    /// handle resolves after a server restart, follows RENAME with the same fileid, is NFS4ERR_STALE after REMOVE, and fh_expire_type is
    /// FH4_PERSISTENT; with the volatile default provider fh_expire_type is FH4_VOLATILE_ANY (RFC 8881 section 5.8.1.3).
    /// </summary>
    internal static class DurableFileHandleV41Cases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const int AttributeWordBits = 32;
        private const int AttributeValueBytes = 4;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41DurableHandleSurvivesRestartRenameAndRemove",
                    displayName: "RFC 8881 4.2.2: an NFSv4.1 deep-path handle resolves after a server restart, keeps naming the file after RENAME and another restart, and is NFS4ERR_STALE after REMOVE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: SurvivesRestartAsync),
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs41FhExpireTypeMatchesHandleProvider",
                    displayName: "RFC 8881 5.8.1.3 and 4.2.3: NFSv4.1 fh_expire_type is FH4_PERSISTENT with a durable provider and FH4_VOLATILE_ANY with the default volatile provider",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: FhExpireTypeAsync),
            };
        }

        private static async Task SurvivesRestartAsync(CancellationToken cancellationToken)
        {
            using DurableFileHandleFixture fixture = new DurableFileHandleFixture();
            byte[] directoryHandle;
            byte[] fileHandle;
            ulong fileIdBefore;
            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress)))
            await using (Nfs41WireTestClient client = await ConnectAsync(server, "durable-41-a", cancellationToken).ConfigureAwait(false))
            {
                COMPOUND4res lookup = await client.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Lookup(DurableFileHandleFixture.FirstDirectory),
                    Nfs41WireOps.Lookup(DurableFileHandleFixture.SecondDirectory),
                    Nfs41WireOps.GetFh(),
                    Nfs41WireOps.Lookup(DurableFileHandleFixture.FileName),
                    Nfs41WireOps.GetFh()).ConfigureAwait(false);
                Nfs41WireAssert.Final(lookup, nfsstat4.NFS4_OK, "LOOKUP of the deep file");
                directoryHandle = lookup.resarray![4].opgetfh!.resok4!.@object!.Value!;
                fileHandle = lookup.resarray![6].opgetfh!.resok4!.@object!.Value!;
                fileIdBefore = await ReadFileIdAsync(client, fileHandle, cancellationToken).ConfigureAwait(false);
            }

            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress)))
            await using (Nfs41WireTestClient client = await ConnectAsync(server, "durable-41-b", cancellationToken).ConfigureAwait(false))
            {
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4_OK, "PUTFH of the deep file handle after a restart");
                Nfs41WireAssert.Final(
                    await client.SendInSessionAsync(
                        cancellationToken,
                        Nfs41WireOps.PutFh(directoryHandle),
                        Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                        Nfs41WireOps.PutFh(directoryHandle),
                        Nfs41WireOps.Rename(DurableFileHandleFixture.FileName, DurableFileHandleFixture.RenamedFileName)).ConfigureAwait(false),
                    nfsstat4.NFS4_OK,
                    "RENAME of the deep file");
            }

            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress)))
            await using (Nfs41WireTestClient client = await ConnectAsync(server, "durable-41-c", cancellationToken).ConfigureAwait(false))
            {
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4_OK, "PUTFH of the renamed file's handle after another restart");
                COMPOUND4res sameHandle = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.Lookup(DurableFileHandleFixture.RenamedFileName), Nfs41WireOps.GetFh()).ConfigureAwait(false);
                Nfs41WireAssert.Final(sameHandle, nfsstat4.NFS4_OK, "LOOKUP of the renamed file");
                Expect(sameHandle.resarray![3].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(fileHandle), "LOOKUP of the renamed file must return its original handle.");
                if (!OperatingSystem.IsWindows())
                {
                    ulong fileIdAfter = await ReadFileIdAsync(client, fileHandle, cancellationToken).ConfigureAwait(false);
                    Expect(fileIdAfter == fileIdBefore, "The fileid must not change across a rename (clients treat a handle whose fileid changes as stale); it went from " + fileIdBefore + " to " + fileIdAfter + ".");
                }
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(directoryHandle), Nfs41WireOps.Remove(DurableFileHandleFixture.RenamedFileName)).ConfigureAwait(false), nfsstat4.NFS4_OK, "REMOVE of the renamed file");
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE, "PUTFH of a removed file's handle");
            }

            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress)))
            await using (Nfs41WireTestClient client = await ConnectAsync(server, "durable-41-d", cancellationToken).ConfigureAwait(false))
            {
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(fileHandle), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE, "PUTFH of a removed file's handle after a restart");
            }
        }

        private static async Task FhExpireTypeAsync(CancellationToken cancellationToken)
        {
            using DurableFileHandleFixture fixture = new DurableFileHandleFixture();
            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.CreateServer(LoopbackAddress)))
            {
                uint persistent = await ReadExpireTypeAsync(server, cancellationToken).ConfigureAwait(false);
                Expect(persistent == (uint)Nfs41Constants.FH4_PERSISTENT, "fh_expire_type with DurableFileHandleProvider must be FH4_PERSISTENT, got " + persistent + ".");
            }

            fixture.StopServer();
            OpenNfsServer volatileServer = new OpenNfsServerBuilder()
                .UseLocalFileSystem()
                .AddExport("/", fixture.ExportDirectory)
                .Build();
            await using (Nfs41WireTestServer server = Nfs41WireTestServer.Start(volatileServer))
            {
                uint volatileType = await ReadExpireTypeAsync(server, cancellationToken).ConfigureAwait(false);
                Expect(volatileType == (uint)Nfs41Constants.FH4_VOLATILE_ANY, "fh_expire_type with the default IntrinsicHandleProvider must be FH4_VOLATILE_ANY, got " + volatileType + ".");
            }
        }

        private static async Task<uint> ReadExpireTypeAsync(Nfs41WireTestServer server, CancellationToken cancellationToken)
        {
            await using Nfs41WireTestClient client = await ConnectAsync(server, "durable-41-expire", cancellationToken).ConfigureAwait(false);
            uint attribute = (uint)Nfs41Constants.FATTR4_FH_EXPIRE_TYPE;
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetAttr(1U << (int)(attribute % AttributeWordBits))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR fh_expire_type");
            byte[] values = result.resarray![2].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!;
            Expect(values.Length == AttributeValueBytes, "fh_expire_type must be one uint32, got " + values.Length + " bytes.");
            return BinaryPrimitives.ReadUInt32BigEndian(values);
        }

        private static async Task<ulong> ReadFileIdAsync(Nfs41WireTestClient client, byte[] handle, CancellationToken cancellationToken)
        {
            uint attribute = (uint)Nfs41Constants.FATTR4_FILEID;
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetAttr(1U << (int)(attribute % AttributeWordBits))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR fileid");
            return BinaryPrimitives.ReadUInt64BigEndian(result.resarray![2].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
            return client;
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
