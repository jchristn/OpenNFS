namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsSeamSupport;

    /// <summary>
    /// Caller-context cases: the AUTH_SYS identity and transport of each RPC call reach the host, which can deny a WRITE
    /// for one uid and allow it for another on the same export (RFC 5531 Appendix A).
    /// </summary>
    internal static class NfsSeamCallerCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "CallerContextV3DeniesUid1000AllowsUid0",
                    displayName: "NFSv3: the host sees the AUTH_SYS caller and denies WRITE for uid 1000 but allows uid 0 on the same export",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteV3Async),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "CallerContextV40DeniesUid1000AllowsUid0",
                    displayName: "NFSv4.0: the host sees the AUTH_SYS caller and denies WRITE for uid 1000 but allows uid 0 on the same export",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: ExecuteV40Async),
            };
        }

        private static async Task ExecuteV3Async(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string fileId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "target.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("original"));
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(server, "0.0.0.0", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);

            OpenNfsV3Status deniedStatus = await WriteV3Async(nfsPort, mountPort, 1000U, "denied!!", cancellationToken).ConfigureAwait(false);
            Require(deniedStatus == OpenNfsV3Status.AccessDenied, "Expected WRITE from uid 1000 to fail with NFS3ERR_ACCES, got " + deniedStatus + ".");
            OpenNfsV3Status allowedStatus = await WriteV3Async(nfsPort, mountPort, 0U, "allowed!", cancellationToken).ConfigureAwait(false);
            Require(allowedStatus == OpenNfsV3Status.Ok, "Expected WRITE from uid 0 to succeed, got " + allowedStatus + ".");
            Require(
                string.Equals(Encoding.ASCII.GetString(fileSystem.GetData(fileId)!), "allowed!", StringComparison.Ordinal),
                "Expected only the uid 0 write to reach the file.");

            IReadOnlyList<NfsCallerContext?> callers = fileSystem.WriteCallers;
            Require(callers.Count == 2, "Expected two WRITE requests at the host, saw " + callers.Count + ".");
            RequireCaller(callers[0], 1000U, protocolVersion: 3, nfsPort);
            RequireCaller(callers[1], 0U, protocolVersion: 3, nfsPort);
            RequireNoPathParsing(fileSystem);
        }

        private static async Task<OpenNfsV3Status> WriteV3Async(int nfsPort, int mountPort, uint uid, string text, CancellationToken cancellationToken)
        {
            await using OpenNfsClient client = CreateClient(nfsPort, mountPort, uid, uid);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/", cancellationToken).ConfigureAwait(false);
            Require(mount.IsSuccess, "MOUNT failed: " + mount.Status);
            OpenNfsV3LookupResult lookup = await client.Directories.LookupV3Async(mount.RootFileHandle.ToArray(), "target.txt", cancellationToken).ConfigureAwait(false);
            Require(lookup.IsSuccess, "LOOKUP failed: " + lookup.Status);
            OpenNfsV3WriteResult write = await client.Files.WriteV3Async(
                lookup.ObjectFileHandle.ToArray(),
                0UL,
                OpenNfsWriteStability.FileSync,
                Encoding.ASCII.GetBytes(text),
                cancellationToken).ConfigureAwait(false);
            return write.Status;
        }

        private static async Task ExecuteV40Async(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            string fileId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "target.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("original"));
            OpenNfsServer server = CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", nfsPort);

            OpenNfsV40Status deniedStatus = await WriteV40Async(nfsPort, 1000U, "denied!!", cancellationToken).ConfigureAwait(false);
            Require(deniedStatus == OpenNfsV40Status.AccessDenied, "Expected WRITE from uid 1000 to fail with NFS4ERR_ACCESS, got " + deniedStatus + ".");
            OpenNfsV40Status allowedStatus = await WriteV40Async(nfsPort, 0U, "allowed!", cancellationToken).ConfigureAwait(false);
            Require(allowedStatus == OpenNfsV40Status.Ok, "Expected WRITE from uid 0 to succeed, got " + allowedStatus + ".");
            Require(
                string.Equals(Encoding.ASCII.GetString(fileSystem.GetData(fileId)!), "allowed!", StringComparison.Ordinal),
                "Expected only the uid 0 write to reach the file.");

            IReadOnlyList<NfsCallerContext?> callers = fileSystem.WriteCallers;
            Require(callers.Count == 2, "Expected two WRITE requests at the host, saw " + callers.Count + ".");
            RequireCaller(callers[0], 1000U, protocolVersion: 4, nfsPort);
            RequireCaller(callers[1], 0U, protocolVersion: 4, nfsPort);
            Require(callers[1]!.SessionId is null && callers[1]!.ClientId is null, "NFSv4.0 has no sessions; expected no session or client ID.");
            RequireNoPathParsing(fileSystem);
        }

        private static async Task<OpenNfsV40Status> WriteV40Async(int nfsPort, uint uid, string text, CancellationToken cancellationToken)
        {
            await using OpenNfsClient client = CreateClient(nfsPort, 0, uid, uid);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsV40LookupResult root = await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
            Require(root.IsSuccess, "PUTROOTFH failed: " + root.Status);
            ulong clientId = await EstablishClientAsync(client, "seam-caller-" + uid, cancellationToken).ConfigureAwait(false);
            OpenNfsV40OpenResult open = await OpenAsync(client, root.ObjectFileHandle.ToArray(), clientId, "owner-" + uid, "target.txt", create: false, cancellationToken).ConfigureAwait(false);
            byte[] fileHandle = open.ObjectFileHandle.ToArray();
            OpenNfsV40StateId stateId = open.StateId!;
            if (open.RequiresConfirmation)
            {
                OpenNfsV40StateIdResult confirm = await client.Files.ConfirmOpenV40Async(fileHandle, stateId, 2U, cancellationToken).ConfigureAwait(false);
                Require(confirm.IsSuccess, "OPEN_CONFIRM failed: " + confirm.Status);
                stateId = confirm.StateId!;
            }

            OpenNfsV40WriteResult write = await client.Files.WriteV40Async(
                fileHandle,
                stateId,
                0UL,
                OpenNfsWriteStability.FileSync,
                Encoding.ASCII.GetBytes(text),
                cancellationToken).ConfigureAwait(false);
            return write.Status;
        }

        private static void RequireCaller(NfsCallerContext? caller, uint uid, int protocolVersion, int nfsPort)
        {
            Require(caller is not null, "Expected the WRITE request to carry a caller context.");
            Require(caller!.AuthFlavor == NfsAuthFlavor.Sys, "Expected AUTH_SYS, got " + caller.AuthFlavor + ".");
            Require(caller.AuthSys is not null, "Expected the AUTH_SYS credential body.");
            Require(caller.Uid == uid && caller.Gid == uid, "Expected uid/gid " + uid + ", got " + caller.Uid + "/" + caller.Gid + ".");
            Require(string.Equals(caller.AuthSys!.MachineName, "seam-client", StringComparison.Ordinal), "Expected the AUTH_SYS machine name.");
            Require(caller.AuthSys.AuxiliaryGids.Count == 1 && caller.AuthSys.AuxiliaryGids[0] == 4242U, "Expected the AUTH_SYS auxiliary gid 4242.");
            Require(caller.ProtocolVersion == protocolVersion && caller.MinorVersion == 0, "Expected NFS version " + protocolVersion + ".0, got " + caller.ProtocolVersion + "." + caller.MinorVersion + ".");
            Require(caller.Transport == NfsTransportKind.Tcp, "Expected TCP transport, got " + caller.Transport + ".");
            Require(caller.RemoteEndPoint is not null && IPAddress.IsLoopback(caller.RemoteEndPoint.Address.IsIPv4MappedToIPv6 ? caller.RemoteEndPoint.Address.MapToIPv4() : caller.RemoteEndPoint.Address), "Expected a loopback remote endpoint.");
            Require(caller.LocalEndPoint is not null && caller.LocalEndPoint.Port == nfsPort, "Expected the local endpoint to be the NFS listener.");
            Require(caller.ClientCertificate is null && caller.GssPrincipal is null, "Expected no TLS certificate or GSS principal for AUTH_SYS over TCP.");
        }
    }
}
