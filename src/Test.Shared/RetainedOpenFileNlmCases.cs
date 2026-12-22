namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V3.Nlm;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 with NLM v4: a file that an NLM lock holder still has locked stays readable and writable through its NFSv3
    /// filehandle after REMOVE, and its handle is NFS3ERR_STALE once the last lock is released (RFC 1813 section 2.3.3:
    /// a server must not invalidate the filehandle of an object that still exists).
    /// </summary>
    internal static class RetainedOpenFileNlmCases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const string WindowsSkipReason = "LocalNfsFileSystem keeps removed files only on Linux and macOS.";
        private const int FirstAssignedPort = 21360;
        private const int LastAssignedPort = 21369;
        private const string CallerName = "retained-nlm-host";
        private const int ProcessId = 4242;
        private const ulong LockLength = 0UL;
        private const uint ReadCount = 4096U;
        private static int _NextPortOffset;
        private static int _NextXid = 0x73000000;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs3NlmLockedFileRemovedUsableUntilUnlock",
                    displayName: "RFC 1813 2.3.3 with NLM v4: after REMOVE of a locked file, NFSv3 READ, WRITE and GETATTR through its handle succeed until the last NLM UNLOCK, then the handle is NFS3ERR_STALE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    skipReason: OperatingSystem.IsWindows() ? WindowsSkipReason : null,
                    executeAsync: LockedFileRemovedAsync),
            };
        }

        private static async Task LockedFileRemovedAsync(CancellationToken cancellationToken)
        {
            using RetainedOpenFileFixture fixture = new RetainedOpenFileFixture(RetainedOpenFileProviderKind.Durable);
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fixture.FileSystem)
                .UseAttributeMutation(fixture.FileSystem)
                .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(fixture.Root, "nlm-handles.json")))
                .UseLocking(new GrantingNfsLocking())
                .WithListenerAddress(LoopbackAddress)
                .AddExport("/", fixture.ExportDirectory)
                .Build();
            NlmV4Service nlm = new NlmV4Service(server);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(server, LoopbackAddress, mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            await using OpenNfsClient client = new OpenNfsClientBuilder()
                .WithServer(LoopbackAddress, nfsPort)
                .WithMountPort(mountPort)
                .WithAuthSysCredentials("retained-nlm", 0U, 0U)
                .Build();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
            Expect(mount.Status == OpenNfsMountV3Status.Ok, "MOUNT must succeed, got " + mount.Status + ".");
            byte[] root = mount.RootFileHandle.ToArray();
            OpenNfsV3LookupResult lookup = await client.Directories.LookupV3Async(root, RetainedOpenFileFixture.OpenFileName, cancellationToken).ConfigureAwait(false);
            Expect(lookup.Status == OpenNfsV3Status.Ok, "LOOKUP must succeed, got " + lookup.Status + ".");
            byte[] handle = lookup.ObjectFileHandle.ToArray();

            OpenNfsNlmV4Status locked = await NlmAsync(nlm, handle, unlock: false, cancellationToken).ConfigureAwait(false);
            Expect(locked == OpenNfsNlmV4Status.Granted, "NLM LOCK must be granted, got " + locked + ".");

            OpenNfsV3DirectoryMutationResult remove = await client.Directories.RemoveFileV3Async(root, RetainedOpenFileFixture.OpenFileName, cancellationToken).ConfigureAwait(false);
            Expect(remove.Status == OpenNfsV3Status.Ok, "REMOVE of the locked file must succeed, got " + remove.Status + ".");
            Expect(!File.Exists(fixture.OpenFilePath), "REMOVE must remove the locked file's name.");
            Expect(fixture.FileSystem.RetainedFileCount == 1, "The locked file must be kept, got " + fixture.FileSystem.RetainedFileCount + " kept files.");

            OpenNfsV3ReadResult read = await client.Files.ReadV3Async(handle, 0UL, ReadCount, cancellationToken).ConfigureAwait(false);
            Expect(read.Status == OpenNfsV3Status.Ok && Encoding.UTF8.GetString(read.Data.ToArray()) == RetainedOpenFileFixture.OriginalContent, "READ through the locked file's handle must read its content, got " + read.Status + ".");
            OpenNfsV3WriteResult write = await client.Files.WriteV3Async(handle, 0UL, OpenNfsWriteStability.FileSync, Encoding.UTF8.GetBytes(RetainedOpenFileFixture.OverwrittenPrefix), cancellationToken).ConfigureAwait(false);
            Expect(write.Status == OpenNfsV3Status.Ok, "WRITE through the locked file's handle must succeed, got " + write.Status + ".");
            OpenNfsV3GetAttributesResult attributes = await client.Files.GetAttributesV3Async(handle, cancellationToken).ConfigureAwait(false);
            Expect(attributes.Status == OpenNfsV3Status.Ok && attributes.Attributes!.SizeBytes == (ulong)RetainedOpenFileFixture.OriginalContent.Length, "GETATTR through the locked file's handle must report its size, got " + attributes.Status + ".");

            OpenNfsNlmV4Status unlocked = await NlmAsync(nlm, handle, unlock: true, cancellationToken).ConfigureAwait(false);
            Expect(unlocked == OpenNfsNlmV4Status.Granted, "NLM UNLOCK must succeed, got " + unlocked + ".");
            Expect(fixture.FileSystem.RetainedFileCount == 0, "The kept file must be released with its last lock.");
            OpenNfsV3GetAttributesResult stale = await client.Files.GetAttributesV3Async(handle, cancellationToken).ConfigureAwait(false);
            Expect(stale.Status == OpenNfsV3Status.Stale, "GETATTR after the last UNLOCK must be NFS3ERR_STALE, got " + stale.Status + ".");
        }

        private static async Task<OpenNfsNlmV4Status> NlmAsync(NlmV4Service nlm, byte[] handle, bool unlock, CancellationToken cancellationToken)
        {
            byte[] ownerHandle = Encoding.UTF8.GetBytes(CallerName + "-oh");
            byte[] arguments = unlock
                ? NlmSuiteSupport.CreateUnlockArguments(new byte[] { 0x02 }, handle, ownerHandle, CallerName, ProcessId, 0UL, LockLength)
                : NlmSuiteSupport.CreateLockArguments(new byte[] { 0x01 }, handle, ownerHandle, CallerName, ProcessId, 0UL, LockLength, block: false, exclusive: true, reclaim: false, state: 1);
            uint procedure = unlock
                ? (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK
                : (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK;
            RpcMessageEnvelope reply = await nlm.DispatchAsync(
                NlmSuiteSupport.CreateCall((uint)Interlocked.Increment(ref _NextXid), procedure, arguments),
                cancellationToken).ConfigureAwait(false);
            OpenNfsClient decoder = new OpenNfsClientBuilder().Build();
            return unlock
                ? decoder.Locks.ReadUnlockV4Result(RpcMessageCodec.Encode(reply)).Status
                : decoder.Locks.ReadLockV4Result(RpcMessageCodec.Encode(reply)).Status;
        }

        private static int ReservePort()
        {
            int span = LastAssignedPort - FirstAssignedPort + 1;
            for (int attempt = 0; attempt < span; attempt++)
            {
                int port = FirstAssignedPort + (Interlocked.Increment(ref _NextPortOffset) % span);
                try
                {
                    TcpListener probe = new TcpListener(IPAddress.Loopback, port);
                    probe.Start();
                    probe.Stop();
                    return port;
                }
                catch (SocketException)
                {
                }
            }

            throw new InvalidOperationException("No free TCP port in the assigned range " + FirstAssignedPort + "-" + LastAssignedPort + ".");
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
