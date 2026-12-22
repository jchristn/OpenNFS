namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Compound;
    using OpenNFS.Client.Internal;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using Test.Shared.Infrastructure;
    using static Test.Shared.ClientV40SuiteSupport;

    /// <summary>
    /// Shared helpers for the storage-seam suites: servers over <see cref="OpaqueIdentityReferenceFileSystem"/>, host ports
    /// from the range assigned to this work (21000-21099), and raw NFSv4.0 operations the grouped client does not expose.
    /// </summary>
    internal static class NfsSeamSupport
    {
        internal const string SuiteId = "NfsSeamSuites";
        internal const int FirstAssignedPort = 21000;
        internal const int LastAssignedPort = 21099;
        private static int _NextPortOffset;

        internal static OpenNfsServer CreateServer(INfsFileSystem fileSystem, string exportSourcePath)
        {
            return new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .WithListenerAddress("0.0.0.0")
                .AddExport("/", exportSourcePath)
                .Build();
        }

        /// <summary>
        /// Returns a free TCP port from the assigned range, cycling through it.
        /// </summary>
        internal static int ReservePort()
        {
            int span = LastAssignedPort - FirstAssignedPort + 1;
            for (int attempt = 0; attempt < span; attempt++)
            {
                int port = FirstAssignedPort + (Interlocked.Increment(ref _NextPortOffset) % span);
                try
                {
                    TcpListener probe = new TcpListener(IPAddress.Any, port);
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

        internal static OpenNfsClient CreateClient(int nfsPort, int mountPort, uint uid, uint gid)
        {
            OpenNfsClientBuilder builder = new OpenNfsClientBuilder()
                .WithServer("127.0.0.1", nfsPort)
                .WithAuthSysCredentials("seam-client", uid, gid, new uint[] { 4242U });
            if (mountPort > 0)
            {
                builder.WithMountPort(mountPort);
            }

            return builder.Build();
        }

        internal static async Task<COMPOUND4res> ExecuteRawAsync(
            OpenNfsClient client,
            IReadOnlyList<OpenNfsCompoundOperation> operations,
            CancellationToken cancellationToken)
        {
            OpenNfsCompoundOperation[] array = new OpenNfsCompoundOperation[operations.Count];
            for (int index = 0; index < operations.Count; index++)
            {
                array[index] = operations[index];
            }

            OpenNfsCompoundReply reply = await client.ExecuteCompoundAsync(
                new OpenNfsCompoundRequest(OpenNfsProtocolVersion.Nfs40, "seam", array),
                OpenNfsOperationIdempotency.NonIdempotent,
                cancellationToken).ConfigureAwait(false);
            return OpenNfsV40ReplyDecoder.ReadCompoundResult(reply.EncodedReply, "NFSv4.0 seam COMPOUND");
        }

        internal static OpenNfsCompoundOperation PutFh(byte[] fileHandle)
        {
            return CreatePutFileHandleOperation(fileHandle);
        }

        internal static OpenNfsCompoundOperation GetFh()
        {
            return new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_GETFH, Array.Empty<byte>());
        }

        internal static OpenNfsCompoundOperation LookupParent()
        {
            return new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_LOOKUPP, Array.Empty<byte>());
        }

        internal static OpenNfsCompoundOperation Read(OpenNfsV40StateId stateId, ulong offset, uint count)
        {
            XdrWriter writer = new XdrWriter();
            new READ4args
            {
                stateid = new stateid4
                {
                    seqid = stateId.SequenceId,
                    other = stateId.Other.ToArray(),
                },
                offset = new offset4
                {
                    Value = offset,
                },
                count = new count4
                {
                    Value = count,
                },
            }.WriteTo(writer);
            return new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_READ, writer.ToArray());
        }

        internal static OpenNfsCompoundOperation ReadDirectory(ulong cookie, byte[] cookieVerifier, uint dirCount, uint maxCount)
        {
            XdrWriter writer = new XdrWriter();
            new READDIR4args
            {
                cookie = new nfs_cookie4
                {
                    Value = cookie,
                },
                cookieverf = new verifier4
                {
                    Value = cookieVerifier,
                },
                dircount = new count4
                {
                    Value = dirCount,
                },
                maxcount = new count4
                {
                    Value = maxCount,
                },
                attr_request = new bitmap4
                {
                    Value = Array.Empty<uint>(),
                },
            }.WriteTo(writer);
            return new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_READDIR, writer.ToArray());
        }

        internal static async Task<ulong> EstablishClientAsync(OpenNfsClient client, string name, CancellationToken cancellationToken)
        {
            OpenNfsV40SetClientIdResult setClientId = await client.Sessions.SetClientIdV40Async(
                name,
                Guid.NewGuid().ToByteArray().AsSpan(0, 8).ToArray(),
                cancellationToken).ConfigureAwait(false);
            Require(setClientId.IsSuccess, "SETCLIENTID failed: " + setClientId.Status);
            OpenNfsV40SessionResult confirm = await client.Sessions.ConfirmClientIdV40Async(
                setClientId.ClientId,
                setClientId.ConfirmationVerifier.ToArray(),
                cancellationToken).ConfigureAwait(false);
            Require(confirm.IsSuccess, "SETCLIENTID_CONFIRM failed: " + confirm.Status);
            return setClientId.ClientId;
        }

        /// <summary>
        /// Opens (creating when asked) and confirms an open, returning the open stateid and the file's handle.
        /// </summary>
        internal static async Task<OpenNfsV40OpenResult> OpenAsync(
            OpenNfsClient client,
            byte[] directoryHandle,
            ulong clientId,
            string owner,
            string name,
            bool create,
            CancellationToken cancellationToken)
        {
            OpenNfsV40OpenResult open = create
                ? await client.Files.CreateAndOpenV40Async(
                    directoryHandle,
                    clientId,
                    owner,
                    name,
                    OpenNfsV40ShareAccess.Both,
                    OpenNfsV40ShareDeny.None,
                    1U,
                    failIfExists: true,
                    cancellationToken).ConfigureAwait(false)
                : await client.Files.OpenExistingV40Async(
                    directoryHandle,
                    clientId,
                    owner,
                    name,
                    OpenNfsV40ShareAccess.Both,
                    OpenNfsV40ShareDeny.None,
                    1U,
                    cancellationToken).ConfigureAwait(false);
            Require(open.IsSuccess && open.StateId is not null, "OPEN of '" + name + "' failed: " + open.Status);
            return open;
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static void RequireStatus(nfsstat4? actual, nfsstat4 expected, string what)
        {
            if (actual != expected)
            {
                throw new InvalidOperationException(what + ": expected " + expected + " but the server returned " + (actual?.ToString() ?? "no status") + ".");
            }
        }

        internal static void RequireNoPathParsing(OpaqueIdentityReferenceFileSystem fileSystem)
        {
            IReadOnlyList<string> unknown = fileSystem.UnknownSourceIds;
            if (unknown.Count > 0)
            {
                throw new InvalidOperationException(
                    "The library passed source identifiers the host never issued (it treated opaque identifiers as paths): "
                    + string.Join(", ", unknown) + ".");
            }
        }
    }
}
