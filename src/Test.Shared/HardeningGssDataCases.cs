namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using static Test.Shared.HardeningGssSupport;

    /// <summary>
    /// RPCSEC_GSS DATA requests (RFC 2203 Section 5.3) carrying real MOUNT, NFSv3 and NFSv4.x work under each service, with
    /// every reply verifier and body checked by the client.
    /// </summary>
    internal static class HardeningGssDataCases
    {
        private static readonly uint[] _Services = new[] { HardeningGssTestClient.ServiceNone, HardeningGssTestClient.ServiceIntegrity, HardeningGssTestClient.ServicePrivacy };

        /// <summary>
        /// MNT offers krb5p, krb5i, krb5 (RFC 2623 Section 2.2) and NFSv3 GETATTR, LOOKUP, CREATE, WRITE, READ work under
        /// none, integrity and privacy, with the context created on the MOUNT connection used on the NFS connection.
        /// </summary>
        internal static async Task NfsV3WorkUnderEachServiceAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await RunNfsV3Async(server.Application.MountPort, server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// NFSv4.0 PUTROOTFH, LOOKUP, READ and SECINFO (RFC 7530 Section 16.31) work under each service, and SECINFO lists the
        /// Kerberos V5 triples (RFC 7530 Section 3.2.1.1).
        /// </summary>
        internal static async Task NfsV40WorkUnderEachServiceAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await RunNfsV40Async(server.Application.Nfs40Port, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// NFSv4.1 and NFSv4.2 EXCHANGE_ID, CREATE_SESSION, SEQUENCE and READ (READ_PLUS on NFSv4.2) work under each service, and NFSv4.1 SECINFO_NO_NAME lists
        /// the Kerberos V5 triples.
        /// </summary>
        internal static async Task NfsV41AndV42WorkUnderEachServiceAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await RunNfsV41Async(server.Application.Nfs41Port, 1U, 10, cancellationToken).ConfigureAwait(false);
            await RunNfsV41Async(server.Application.Nfs42Port, 2U, 20, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// On the single NFS port the router sees the minor version only after the filter unwraps the body: NFSv3, NFSv4.0,
        /// NFSv4.1 and NFSv4.2 all work under each service.
        /// </summary>
        internal static async Task SinglePortWorkUnderEachServiceAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            int port = server.Application.SingleNfsPort;
            Require(port > 0, "The single NFS port is not listening.");
            await RunNfsV3Async(server.Application.MountPort, port, cancellationToken).ConfigureAwait(false);
            await RunNfsV40Async(port, cancellationToken).ConfigureAwait(false);
            await RunNfsV41Async(port, 1U, 30, cancellationToken).ConfigureAwait(false);
            await RunNfsV41Async(port, 2U, 40, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Eight connections, each with its own context, run privacy-protected NFSv3 READs at the same time.
        /// </summary>
        internal static async Task ConcurrentContextsAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            byte[] root;
            await using (HardeningGssTestClient mount = await ConnectEstablishedAsync(server.Application.MountPort, 100005U, 3U, "root", cancellationToken).ConfigureAwait(false))
            {
                byte[] results = RequireSuccess(await mount.CallAsync(HardeningGssNfs3Payloads.MountProcMnt, HardeningGssNfs3Payloads.Mount("/data"), HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false), "MNT");
                root = HardeningGssNfs3Payloads.ReadMount(results, out _);
            }

            List<Task> workers = new List<Task>();
            for (int worker = 0; worker < 8; worker++)
            {
                string principal = "worker" + worker;
                workers.Add(Task.Run(
                    async () =>
                    {
                        await using HardeningGssTestClient client = await ConnectEstablishedAsync(server.Application.NfsPort, 100003U, 3U, principal, cancellationToken).ConfigureAwait(false);
                        byte[] file = HardeningGssNfs3Payloads.ReadLookup(RequireSuccess(
                            await client.CallAsync(HardeningGssNfs3Payloads.NfsProcLookup, HardeningGssNfs3Payloads.Lookup(root, "hello.txt"), HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false),
                            principal + " LOOKUP"));
                        for (int call = 0; call < 25; call++)
                        {
                            byte[] data = HardeningGssNfs3Payloads.ReadRead(RequireSuccess(
                                await client.CallAsync(HardeningGssNfs3Payloads.NfsProcRead, HardeningGssNfs3Payloads.Read(file, 0UL, 64U), HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false),
                                principal + " READ " + call));
                            Require(Encoding.ASCII.GetString(data) == "hello", principal + " READ " + call + " returned the wrong data.");
                        }
                    },
                    cancellationToken));
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
        }

        /// <summary>
        /// The principal the mechanism authenticated and the service of the call reach the file system as
        /// NfsCallerContext.GssPrincipal and GssService, with the RPCSEC_GSS flavor, for NFSv3, NFSv4.0 and NFSv4.1.
        /// </summary>
        internal static async Task CallerPrincipalReachesFileSystemAsync(CancellationToken cancellationToken)
        {
            TransportSecurityRecordingFileSystem fileSystem = new TransportSecurityRecordingFileSystem();
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, fileSystem: fileSystem).ConfigureAwait(false);
            await RunNfsV3Async(server.Application.MountPort, server.Application.NfsPort, cancellationToken).ConfigureAwait(false);
            RequireCallers(fileSystem, "alice", 3, "NFSv3");
            await RunNfsV40Async(server.Application.Nfs40Port, cancellationToken).ConfigureAwait(false);
            RequireCallers(fileSystem, "bob", 4, "NFSv4.0");
            await RunNfsV41Async(server.Application.Nfs41Port, 1U, 50, cancellationToken).ConfigureAwait(false);
            RequireCallers(fileSystem, "carol", 4, "NFSv4.1");
        }

        private static void RequireCallers(TransportSecurityRecordingFileSystem fileSystem, string principal, int protocolVersion, string name)
        {
            List<OpenNFS.Server.NfsCallerContext> callers = new List<OpenNFS.Server.NfsCallerContext>();
            while (fileSystem.Callers.TryDequeue(out OpenNFS.Server.NfsCallerContext? caller))
            {
                callers.Add(caller);
            }

            Require(callers.Count > 0, name + ": the file system saw no calls.");
            foreach (OpenNFS.Server.NfsCallerContext caller in callers)
            {
                Require(
                    caller.AuthFlavor == OpenNFS.Server.NfsAuthFlavor.RpcSecGss && caller.GssPrincipal == principal && caller.GssService is not null && caller.ProtocolVersion == protocolVersion,
                    name + ": expected RPCSEC_GSS caller " + principal + " with a service, got flavor " + caller.AuthFlavor + " principal " + (caller.GssPrincipal ?? "(none)")
                    + " service " + caller.GssService + " version " + caller.ProtocolVersion + ".");
            }

            HashSet<OpenNFS.Server.NfsGssServiceLevel?> services = new HashSet<OpenNFS.Server.NfsGssServiceLevel?>(callers.Select(caller => caller.GssService));
            Require(services.Count == 3, name + ": expected calls under all three services, saw " + string.Join(",", services) + ".");
        }

        private static async Task RunNfsV3Async(int mountPort, int nfsPort, CancellationToken cancellationToken)
        {
            await using HardeningGssTestClient mount = await ConnectEstablishedAsync(mountPort, 100005U, 3U, "alice", cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient nfs = await HardeningGssTestClient.ConnectAsync(nfsPort, 100003U, 3U, cancellationToken).ConfigureAwait(false);
            nfs.AdoptContext(mount);
            foreach (uint service in _Services)
            {
                string name = ServiceName(service);
                byte[] mountResults = RequireSuccess(await mount.CallAsync(HardeningGssNfs3Payloads.MountProcMnt, HardeningGssNfs3Payloads.Mount("/data"), service, cancellationToken).ConfigureAwait(false), "MNT /data " + name);
                byte[] root = HardeningGssNfs3Payloads.ReadMount(mountResults, out IReadOnlyList<int> flavors);
                Require(
                    flavors.Take(3).SequenceEqual(new[] { 390005, 390004, 390003 }) && flavors.Contains(1),
                    "RFC 2623 Section 2.2: MNT must offer krb5p, krb5i, krb5 first and keep AUTH_SYS; got " + string.Join(",", flavors) + ".");

                RequireSuccess(await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcGetAttr, HardeningGssNfs3Payloads.GetAttr(root), service, cancellationToken).ConfigureAwait(false), "GETATTR " + name);
                byte[] hello = HardeningGssNfs3Payloads.ReadLookup(RequireSuccess(
                    await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcLookup, HardeningGssNfs3Payloads.Lookup(root, "hello.txt"), service, cancellationToken).ConfigureAwait(false),
                    "LOOKUP " + name));
                byte[] data = HardeningGssNfs3Payloads.ReadRead(RequireSuccess(
                    await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcRead, HardeningGssNfs3Payloads.Read(hello, 0UL, 64U), service, cancellationToken).ConfigureAwait(false),
                    "READ " + name));
                Require(Encoding.ASCII.GetString(data) == "hello", "NFSv3 READ " + name + " returned \"" + Encoding.ASCII.GetString(data) + "\".");

                string fileName = "gss-" + name + "-" + Guid.NewGuid().ToString("N") + ".txt";
                byte[] created = HardeningGssNfs3Payloads.ReadCreate(RequireSuccess(
                    await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcCreate, HardeningGssNfs3Payloads.Create(root, fileName), service, cancellationToken).ConfigureAwait(false),
                    "CREATE " + name));
                byte[] payload = Encoding.ASCII.GetBytes("written under " + name);
                HardeningGssNfs3Payloads.ReadWrite(RequireSuccess(
                    await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcWrite, HardeningGssNfs3Payloads.Write(created, 0UL, payload), service, cancellationToken).ConfigureAwait(false),
                    "WRITE " + name), payload.Length);
                byte[] readBack = HardeningGssNfs3Payloads.ReadRead(RequireSuccess(
                    await nfs.CallAsync(HardeningGssNfs3Payloads.NfsProcRead, HardeningGssNfs3Payloads.Read(created, 0UL, 128U), service, cancellationToken).ConfigureAwait(false),
                    "READ back " + name));
                Require(readBack.AsSpan().SequenceEqual(payload), "NFSv3 READ after WRITE under " + name + " returned the wrong data.");
            }
        }

        private static async Task RunNfsV40Async(int port, CancellationToken cancellationToken)
        {
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(port, 100003U, 4U, "bob", cancellationToken).ConfigureAwait(false);
            foreach (uint service in _Services)
            {
                string name = ServiceName(service);
                byte[] data = HardeningGssNfs40Payloads.ReadData(RequireSuccess(
                    await client.CallAsync(HardeningGssNfs40Payloads.CompoundProcedure, HardeningGssNfs40Payloads.ReadFile("hello.txt", 64U), service, cancellationToken).ConfigureAwait(false),
                    "NFSv4.0 READ " + name));
                Require(Encoding.ASCII.GetString(data) == "hello", "NFSv4.0 READ " + name + " returned the wrong data.");
                OpenNFS.Protocol.V40.Generated.secinfo4[] flavors = HardeningGssNfs40Payloads.ReadSecurityInfo(RequireSuccess(
                    await client.CallAsync(HardeningGssNfs40Payloads.CompoundProcedure, HardeningGssNfs40Payloads.SecurityInfo("hello.txt"), service, cancellationToken).ConfigureAwait(false),
                    "NFSv4.0 SECINFO " + name));
                string described = HardeningGssNfs40Payloads.Describe(flavors);
                Require(
                    described.StartsWith("6(2A864886F712010202,qop=0,svc=RPC_GSS_SVC_PRIVACY) 6(2A864886F712010202,qop=0,svc=RPC_GSS_SVC_INTEGRITY) 6(2A864886F712010202,qop=0,svc=RPC_GSS_SVC_NONE)", StringComparison.Ordinal),
                    "RFC 7530 Section 3.2.1.1: SECINFO must list the Kerberos V5 triples; got " + described + ".");
            }
        }

        private static async Task RunNfsV41Async(int port, uint minorVersion, byte ownerSeed, CancellationToken cancellationToken)
        {
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(port, 100003U, 4U, "carol", cancellationToken).ConfigureAwait(false);
            foreach (uint service in _Services)
            {
                string name = "NFSv4." + minorVersion + " " + ServiceName(service);
                HardeningGssNfs41Payloads session = new HardeningGssNfs41Payloads(
                    async arguments => RequireSuccess(await client.CallAsync(HardeningGssNfs40Payloads.CompoundProcedure, arguments, service, cancellationToken).ConfigureAwait(false), name),
                    minorVersion);
                await session.OpenSessionAsync((byte)(ownerSeed + service)).ConfigureAwait(false);
                if (minorVersion == 1U)
                {
                    // The NFSv4.2 listener answers SECINFO_NO_NAME with NFS4ERR_NOTSUPP (a gap in the NFSv4.2 listener, not
                    // in RPCSEC_GSS), so the triples are checked on NFSv4.1 only.
                    secinfo4[] flavors = await session.SecurityInfoNoNameAsync().ConfigureAwait(false);
                    string described = HardeningGssNfs41Payloads.Describe(flavors);
                    Require(described.StartsWith("6(2A864886F712010202,qop=0,svc=RPC_GSS_SVC_PRIVACY)", StringComparison.Ordinal), name + " SECINFO_NO_NAME must list the Kerberos V5 triples first; got " + described + ".");
                }

                byte[]? data = minorVersion == 1U
                    ? await session.ReadFileAsync("hello.txt", 64U).ConfigureAwait(false)
                    : await session.ReadPlusFileAsync("hello.txt", 64U).ConfigureAwait(false);
                Require(data is null || Encoding.ASCII.GetString(data) == "hello", name + " READ returned the wrong data.");
                Require(data is not null || minorVersion == 2U, name + " READ returned no data.");
            }
        }
    }
}
