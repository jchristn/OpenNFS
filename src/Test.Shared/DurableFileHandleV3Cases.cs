namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Hosting;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 filehandles across a server restart: NFSv3 has no volatile handles, so a handle stays valid until its object
    /// is removed (RFC 1813 section 2.3.3). With <c>DurableFileHandleProvider</c> a deep-path handle resolves after a
    /// restart, follows RENAME with the same fileid, and is NFS3ERR_STALE after REMOVE.
    /// </summary>
    internal static class DurableFileHandleV3Cases
    {
        private const string LoopbackAddress = "127.0.0.1";
        private const int FirstAssignedPort = 21350;
        private const int LastAssignedPort = 21359;
        private static int _NextPortOffset;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "Nfs3DurableHandleSurvivesRestartRenameAndRemove",
                    displayName: "RFC 1813 2.3.3: an NFSv3 deep-path handle resolves after a server restart, keeps naming the file after RENAME and another restart, and is NFS3ERR_STALE after REMOVE",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: SurvivesRestartAsync),
            };
        }

        private static async Task SurvivesRestartAsync(CancellationToken cancellationToken)
        {
            using DurableFileHandleFixture fixture = new DurableFileHandleFixture();
            byte[] directoryHandle;
            byte[] fileHandle;
            ulong fileIdBefore;
            await using (Session session = await Session.StartAsync(fixture, cancellationToken).ConfigureAwait(false))
            {
                OpenNfsMountV3Result mount = await session.Client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
                Expect(mount.Status == OpenNfsMountV3Status.Ok, "MOUNT must succeed, got " + mount.Status + ".");
                byte[] first = await LookupAsync(session.Client, mount.RootFileHandle.ToArray(), DurableFileHandleFixture.FirstDirectory, cancellationToken).ConfigureAwait(false);
                directoryHandle = await LookupAsync(session.Client, first, DurableFileHandleFixture.SecondDirectory, cancellationToken).ConfigureAwait(false);
                fileHandle = await LookupAsync(session.Client, directoryHandle, DurableFileHandleFixture.FileName, cancellationToken).ConfigureAwait(false);
                fileIdBefore = (await session.Client.Files.GetAttributesV3Async(fileHandle, cancellationToken).ConfigureAwait(false)).Attributes!.FileId;
            }

            await using (Session session = await Session.StartAsync(fixture, cancellationToken).ConfigureAwait(false))
            {
                await ExpectStatusAsync(session.Client, fileHandle, OpenNfsV3Status.Ok, "GETATTR of the deep file handle after a restart", cancellationToken).ConfigureAwait(false);
                OpenNfsV3RenameResult rename = await session.Client.Directories.RenameV3Async(directoryHandle, DurableFileHandleFixture.FileName, directoryHandle, DurableFileHandleFixture.RenamedFileName, cancellationToken).ConfigureAwait(false);
                Expect(rename.Status == OpenNfsV3Status.Ok, "RENAME must succeed, got " + rename.Status + ".");
            }

            await using (Session session = await Session.StartAsync(fixture, cancellationToken).ConfigureAwait(false))
            {
                await ExpectStatusAsync(session.Client, fileHandle, OpenNfsV3Status.Ok, "GETATTR of the renamed file's handle after another restart", cancellationToken).ConfigureAwait(false);
                if (!OperatingSystem.IsWindows())
                {
                    ulong fileIdAfter = (await session.Client.Files.GetAttributesV3Async(fileHandle, cancellationToken).ConfigureAwait(false)).Attributes!.FileId;
                    Expect(fileIdAfter == fileIdBefore, "The fileid must not change across a rename (clients treat a handle whose fileid changes as stale); it went from " + fileIdBefore + " to " + fileIdAfter + ".");
                }

                byte[] renamed = await LookupAsync(session.Client, directoryHandle, DurableFileHandleFixture.RenamedFileName, cancellationToken).ConfigureAwait(false);
                Expect(renamed.AsSpan().SequenceEqual(fileHandle), "LOOKUP of the renamed file must return its original handle.");
                OpenNfsV3DirectoryMutationResult remove = await session.Client.Directories.RemoveFileV3Async(directoryHandle, DurableFileHandleFixture.RenamedFileName, cancellationToken).ConfigureAwait(false);
                Expect(remove.Status == OpenNfsV3Status.Ok, "REMOVE must succeed, got " + remove.Status + ".");
                await ExpectStatusAsync(session.Client, fileHandle, OpenNfsV3Status.Stale, "GETATTR of a removed file's handle", cancellationToken).ConfigureAwait(false);
            }

            await using (Session session = await Session.StartAsync(fixture, cancellationToken).ConfigureAwait(false))
            {
                await ExpectStatusAsync(session.Client, fileHandle, OpenNfsV3Status.Stale, "GETATTR of a removed file's handle after a restart", cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<byte[]> LookupAsync(OpenNfsClient client, byte[] directory, string name, CancellationToken cancellationToken)
        {
            OpenNfsV3LookupResult lookup = await client.Directories.LookupV3Async(directory, name, cancellationToken).ConfigureAwait(false);
            Expect(lookup.Status == OpenNfsV3Status.Ok, "LOOKUP " + name + " must succeed, got " + lookup.Status + ".");
            return lookup.ObjectFileHandle.ToArray();
        }

        private static async Task ExpectStatusAsync(OpenNfsClient client, byte[] handle, OpenNfsV3Status expected, string what, CancellationToken cancellationToken)
        {
            OpenNfsV3GetAttributesResult result = await client.Files.GetAttributesV3Async(handle, cancellationToken).ConfigureAwait(false);
            Expect(result.Status == expected, what + " must be " + expected + ", got " + result.Status + ".");
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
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

        private sealed class Session : IAsyncDisposable
        {
            private readonly OpenNfsTcpServerHost _Host;

            private Session(OpenNfsTcpServerHost host, OpenNfsClient client)
            {
                _Host = host;
                Client = client;
            }

            internal OpenNfsClient Client { get; }

            internal static async Task<Session> StartAsync(DurableFileHandleFixture fixture, CancellationToken cancellationToken)
            {
                int mountPort = ReservePort();
                int nfsPort = ReservePort();
                OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(fixture.CreateServer(LoopbackAddress), LoopbackAddress, mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
                OpenNfsClient client = new OpenNfsClientBuilder()
                    .WithServer(LoopbackAddress, nfsPort)
                    .WithMountPort(mountPort)
                    .WithAuthSysCredentials("durable-v3", 0U, 0U)
                    .Build();
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                return new Session(host, client);
            }

            public async ValueTask DisposeAsync()
            {
                await Client.DisposeAsync().ConfigureAwait(false);
                await _Host.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
