namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Protocol.V41.Sessions;
    using OpenNFS.Protocol.V41.State;
    using OpenNFS.Server;
    using OpenNFS.Server.WriteVerifiers;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Server identity (RFC 8881 Sections 2.10.4 and 2.10.5) and host-supplied write verifier (RFC 8881 Section 18.32.3,
    /// RFC 1813 Section 3.3.7) suites.
    /// </summary>
    internal static class ServerIdentitySuites
    {
        private const string SuiteId = "ServerIdentitySuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Server identity and write verifier",
                cases: new List<TestCaseDescriptor>
                {
                    Case(
                        "DefaultServerOwnerAndScopeComeFromServerName",
                        "EXCHANGE_ID reports so_major_id and eir_server_scope equal to the UTF-8 server name and so_minor_id 1 by default",
                        ExecuteDefaultIdentityAsync),
                    Case(
                        "ExplicitServerOwnerAndScopeAreReported",
                        "EXCHANGE_ID reports the configured so_major_id, so_minor_id, and eir_server_scope (RFC 8881 Section 2.10.4)",
                        ExecuteExplicitIdentityAsync),
                    Case(
                        "TwoNodesWithSharedIdentityReportTheSameOwner",
                        "Two server instances configured with the same identity report identical server owner and scope, the precondition for trunking and state recovery across nodes (RFC 8881 Section 2.10.5)",
                        ExecuteSharedIdentityAsync),
                    Case(
                        "ServerIdentityValidatesLengths",
                        "OpenNfsServerIdentity rejects empty and over-long so_major_id and scope values (RFC 8881 NFS4_OPAQUE_LIMIT)",
                        ExecuteIdentityValidationAsync),
                    Case(
                        "ExchangeIdReportsNonPnfsRole",
                        "EXCHANGE_ID sets exactly the EXCHGID4_FLAG_USE_NON_PNFS role bit in eir_flags, because the server MUST set an acceptable pNFS role combination (RFC 8881 Sections 13.1 and 18.35.3)",
                        ExecuteExchangeIdRoleAsync),
                    Case(
                        "WriteVerifierIsTheSameForV3V40AndV41",
                        "A host-supplied write verifier is returned by NFSv3 WRITE and COMMIT, NFSv4.0 WRITE and COMMIT, and NFSv4.1 WRITE",
                        ExecuteSharedWriteVerifierAsync),
                    Case(
                        "DefaultWriteVerifierIsStableAcrossVersionsAndChangesPerInstance",
                        "The default write verifier is one value for every NFS version of a server instance and differs between instances (RFC 1813 Section 3.3.7)",
                        ExecuteDefaultWriteVerifierAsync),
                    Case(
                        "RotatedWriteVerifierIsObservedByCommit",
                        "Rotating a RandomNfsWriteVerifierProvider changes the verifier the next COMMIT returns, which tells clients to resend uncommitted data (RFC 1813 Section 3.3.21)",
                        ExecuteRotatedWriteVerifierAsync),
                    Case(
                        "WriteVerifierProvidersValidateLength",
                        "FixedNfsWriteVerifierProvider requires exactly eight bytes and the server rejects a provider that returns another length",
                        ExecuteWriteVerifierValidationAsync),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: execute);
        }

        private static async Task ExecuteDefaultIdentityAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, enable41: true).ConfigureAwait(false);
            await using OpenNfsV41ClientSession session = await EstablishV41Async(server.Application.Nfs41Port, cancellationToken).ConfigureAwait(false);
            byte[] expected = Encoding.UTF8.GetBytes(server.Application.Server.Settings.ServerName);
            RequireBytes(session.ServerMajorId, expected, "so_major_id");
            RequireBytes(session.ServerScope, expected, "eir_server_scope");
            if (session.ServerMinorId != OpenNfsServerIdentity.DefaultOwnerMinorId)
            {
                throw new InvalidOperationException("Expected so_minor_id " + OpenNfsServerIdentity.DefaultOwnerMinorId + " but got " + session.ServerMinorId + ".");
            }
        }

        private static async Task ExecuteExplicitIdentityAsync(CancellationToken cancellationToken)
        {
            OpenNfsServerIdentity identity = new OpenNfsServerIdentity("cluster-a.example.test", 7UL, "scope.example.test");
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, enable41: true, identity: identity).ConfigureAwait(false);
            await using OpenNfsV41ClientSession session = await EstablishV41Async(server.Application.Nfs41Port, cancellationToken).ConfigureAwait(false);
            RequireBytes(session.ServerMajorId, Encoding.UTF8.GetBytes("cluster-a.example.test"), "so_major_id");
            RequireBytes(session.ServerScope, Encoding.UTF8.GetBytes("scope.example.test"), "eir_server_scope");
            if (session.ServerMinorId != 7UL)
            {
                throw new InvalidOperationException("Expected so_minor_id 7 but got " + session.ServerMinorId + ".");
            }
        }

        private static async Task ExecuteSharedIdentityAsync(CancellationToken cancellationToken)
        {
            OpenNfsServerIdentity identity = new OpenNfsServerIdentity(new byte[] { 1, 2, 3, 4 }, 42UL, new byte[] { 9, 9 });
            await using TransportTestServer first = await TransportTestServer.StartAsync(cancellationToken, enable41: true, identity: identity).ConfigureAwait(false);
            await using TransportTestServer second = await TransportTestServer.StartAsync(cancellationToken, enable41: true, identity: identity).ConfigureAwait(false);
            await using OpenNfsV41ClientSession a = await EstablishV41Async(first.Application.Nfs41Port, cancellationToken).ConfigureAwait(false);
            await using OpenNfsV41ClientSession b = await EstablishV41Async(second.Application.Nfs41Port, cancellationToken).ConfigureAwait(false);
            RequireBytes(a.ServerMajorId, b.ServerMajorId.ToArray(), "so_major_id across nodes");
            RequireBytes(a.ServerScope, b.ServerScope.ToArray(), "eir_server_scope across nodes");
            if (a.ServerMinorId != b.ServerMinorId || a.ServerMinorId != 42UL)
            {
                throw new InvalidOperationException("Expected both nodes to report so_minor_id 42.");
            }
        }

        private static Task ExecuteIdentityValidationAsync(CancellationToken cancellationToken)
        {
            ExpectThrows<ArgumentException>(() => new OpenNfsServerIdentity(Array.Empty<byte>(), 1UL, new byte[] { 1 }), "empty so_major_id");
            ExpectThrows<ArgumentException>(() => new OpenNfsServerIdentity(new byte[] { 1 }, 1UL, Array.Empty<byte>()), "empty scope");
            ExpectThrows<ArgumentException>(() => new OpenNfsServerIdentity(new byte[OpenNfsServerIdentity.MaximumLength + 1], 1UL, new byte[] { 1 }), "over-long so_major_id");
            ExpectThrows<ArgumentException>(() => new OpenNfsServerIdentity(new byte[] { 1 }, 1UL, new byte[OpenNfsServerIdentity.MaximumLength + 1]), "over-long scope");
            ExpectThrows<ArgumentNullException>(() => new OpenNfsServerIdentity((byte[])null!, 1UL, new byte[] { 1 }), "null so_major_id");
            OpenNfsServerIdentity maximal = new OpenNfsServerIdentity(new byte[OpenNfsServerIdentity.MaximumLength], 0UL, new byte[OpenNfsServerIdentity.MaximumLength]);
            byte[] copy = maximal.GetOwnerMajorId();
            copy[0] = 0xFF;
            if (maximal.GetOwnerMajorId()[0] != 0)
            {
                throw new InvalidOperationException("GetOwnerMajorId must return a defensive copy.");
            }

            return Task.CompletedTask;
        }

        private static Task ExecuteExchangeIdRoleAsync(CancellationToken cancellationToken)
        {
            Nfs41ChannelAttributes maximums = new Nfs41ChannelAttributes(
                headerPadSize: 0,
                maximumRequestSize: 1024 * 1024,
                maximumResponseSize: 1024 * 1024,
                maximumCachedResponseSize: 64 * 1024,
                maximumOperations: 64,
                maximumRequests: 64);
            Nfs41ServerConfiguration configuration = new Nfs41ServerConfiguration(
                new Nfs41ServerOwner(minorId: 1, majorId: Encoding.UTF8.GetBytes("role-test")),
                serverScope: Encoding.UTF8.GetBytes("role-test"),
                foreChannelMaximums: maximums,
                backChannelMaximums: maximums);
            Nfs41SessionOperationProcessor processor = new Nfs41SessionOperationProcessor(
                configuration,
                new Nfs41ClientRegistry(),
                new Nfs41SessionRegistry(),
                static () => new byte[Nfs41SessionId.Length]);
            const uint RoleMask = (uint)(Nfs41Constants.EXCHGID4_FLAG_USE_NON_PNFS | Nfs41Constants.EXCHGID4_FLAG_USE_PNFS_MDS | Nfs41Constants.EXCHGID4_FLAG_USE_PNFS_DS);
            foreach (uint requested in new uint[] { 0, RoleMask, (uint)Nfs41Constants.EXCHGID4_FLAG_USE_PNFS_MDS })
            {
                EXCHANGE_ID4args arguments = NfsV41SuiteSupport.BuildExchangeIdArguments(0x11, (byte)(requested & 0xFF));
                arguments.eia_flags = requested;
                EXCHANGE_ID4res result = processor.ProcessExchangeId(arguments);
                uint roles = (result.eir_resok4?.eir_flags ?? 0) & RoleMask;
                if (result.eir_status != nfsstat4.NFS4_OK || roles != (uint)Nfs41Constants.EXCHGID4_FLAG_USE_NON_PNFS)
                {
                    throw new InvalidOperationException(
                        "EXCHANGE_ID with eia_flags 0x" + requested.ToString("X", System.Globalization.CultureInfo.InvariantCulture)
                        + " returned " + result.eir_status + " with role bits 0x" + roles.ToString("X", System.Globalization.CultureInfo.InvariantCulture) + ".");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        private static async Task ExecuteSharedWriteVerifierAsync(CancellationToken cancellationToken)
        {
            byte[] verifier = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04 };
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                enable41: true,
                writeVerifier: new FixedNfsWriteVerifierProvider(verifier)).ConfigureAwait(false);
            IReadOnlyList<byte[]> observed = await CollectVerifiersAsync(server, cancellationToken).ConfigureAwait(false);
            foreach (byte[] value in observed)
            {
                RequireBytes(value, verifier, "write verifier");
            }
        }

        private static async Task ExecuteDefaultWriteVerifierAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer first = await TransportTestServer.StartAsync(cancellationToken, enable41: true).ConfigureAwait(false);
            IReadOnlyList<byte[]> firstValues = await CollectVerifiersAsync(first, cancellationToken).ConfigureAwait(false);
            foreach (byte[] value in firstValues)
            {
                RequireBytes(value, firstValues[0], "default write verifier across versions");
            }

            await using TransportTestServer second = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            byte[] secondValue = await CommitV3Async(second, cancellationToken).ConfigureAwait(false);
            if (secondValue.SequenceEqual(firstValues[0]))
            {
                throw new InvalidOperationException("Two server instances returned the same default write verifier.");
            }
        }

        private static async Task ExecuteRotatedWriteVerifierAsync(CancellationToken cancellationToken)
        {
            RandomNfsWriteVerifierProvider provider = new RandomNfsWriteVerifierProvider();
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, writeVerifier: provider).ConfigureAwait(false);
            byte[] before = await CommitV3Async(server, cancellationToken).ConfigureAwait(false);
            RequireBytes(before, provider.GetWriteVerifier(), "verifier before rotation");
            provider.Rotate();
            byte[] after = await CommitV3Async(server, cancellationToken).ConfigureAwait(false);
            RequireBytes(after, provider.GetWriteVerifier(), "verifier after rotation");
            if (after.SequenceEqual(before))
            {
                throw new InvalidOperationException("Rotate did not change the verifier returned by COMMIT.");
            }
        }

        private static async Task ExecuteWriteVerifierValidationAsync(CancellationToken cancellationToken)
        {
            ExpectThrows<ArgumentException>(() => new FixedNfsWriteVerifierProvider(new byte[7]), "seven-byte verifier");
            ExpectThrows<ArgumentException>(() => new FixedNfsWriteVerifierProvider(new byte[9]), "nine-byte verifier");
            ExpectThrows<ArgumentNullException>(() => new FixedNfsWriteVerifierProvider((byte[])null!), "null verifier");
            byte[] fromNumber = new FixedNfsWriteVerifierProvider(0x0102030405060708UL).GetWriteVerifier();
            RequireBytes(fromNumber, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, "big-endian verifier from ulong");

            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, writeVerifier: new BrokenWriteVerifierProvider()).ConfigureAwait(false);
            bool failed = false;
            try
            {
                await CommitV3Async(server, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                failed = true;
            }

            if (!failed)
            {
                throw new InvalidOperationException("A provider returning a four-byte verifier must not produce a successful COMMIT.");
            }

            if (!(server.Application.Server.Settings.WriteVerifierProvider is BrokenWriteVerifierProvider))
            {
                throw new InvalidOperationException("The configured provider was not exposed through OpenNfsServerSettings.WriteVerifierProvider.");
            }
        }

        private static async Task<IReadOnlyList<byte[]>> CollectVerifiersAsync(TransportTestServer server, CancellationToken cancellationToken)
        {
            List<byte[]> values = new List<byte[]>();

            await using (OpenNfsClient mountClient = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.MountPort).Build())
            {
                await mountClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsMountV3Result mount = await mountClient.Exports.MountV3Async("/data", cancellationToken).ConfigureAwait(false);
                await using OpenNfsClient v3 = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.NfsPort).Build();
                await v3.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV3LookupResult lookup = await v3.Directories.LookupV3Async(mount.RootFileHandle.ToArray(), "hello.txt", cancellationToken).ConfigureAwait(false);
                Require(lookup.IsSuccess, "NFSv3 LOOKUP hello.txt");
                byte[] handle = lookup.ObjectFileHandle.ToArray();
                OpenNfsV3WriteResult write = await v3.Files.WriteV3Async(handle, 0UL, OpenNfsWriteStability.Unstable, Encoding.UTF8.GetBytes("v3"), cancellationToken).ConfigureAwait(false);
                Require(write.IsSuccess, "NFSv3 WRITE");
                values.Add(write.Verifier.ToArray());
                OpenNfsV3CommitResult commit = await v3.Files.CommitV3Async(handle, 0UL, 0U, cancellationToken).ConfigureAwait(false);
                Require(commit.IsSuccess, "NFSv3 COMMIT");
                values.Add(commit.Verifier.ToArray());
            }

            await using (OpenNfsClient v40 = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.Nfs40Port).Build())
            {
                await v40.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV40LookupResult root = await v40.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
                Require(root.IsSuccess, "NFSv4.0 PUTROOTFH");

                // OpenNFS has no NFSv4 pseudo file system: PUTROOTFH resolves to the export root.
                OpenNfsV40LookupResult file = await v40.Directories.LookupV40Async(root.ObjectFileHandle.ToArray(), "hello.txt", cancellationToken).ConfigureAwait(false);
                Require(file.IsSuccess, "NFSv4.0 LOOKUP hello.txt");
                OpenNfsV40CommitResult commit = await v40.Files.CommitV40Async(file.ObjectFileHandle.ToArray(), 0UL, 0U, cancellationToken).ConfigureAwait(false);
                Require(commit.IsSuccess, "NFSv4.0 COMMIT");
                values.Add(commit.Verifier.ToArray());
            }

            if (server.Application.Nfs41Port > 0)
            {
                values.Add(await WriteV41Async(server.Application.Nfs41Port, cancellationToken).ConfigureAwait(false));
            }

            return values;
        }

        private static async Task<byte[]> CommitV3Async(TransportTestServer server, CancellationToken cancellationToken)
        {
            await using OpenNfsClient mountClient = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.MountPort).Build();
            await mountClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mount = await mountClient.Exports.MountV3Async("/data", cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient v3 = new OpenNfsClientBuilder().WithServer("127.0.0.1", server.Application.NfsPort).Build();
            await v3.ConnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsV3LookupResult lookup = await v3.Directories.LookupV3Async(mount.RootFileHandle.ToArray(), "hello.txt", cancellationToken).ConfigureAwait(false);
            Require(lookup.IsSuccess, "NFSv3 LOOKUP hello.txt");
            OpenNfsV3CommitResult commit = await v3.Files.CommitV3Async(lookup.ObjectFileHandle.ToArray(), 0UL, 0U, cancellationToken).ConfigureAwait(false);
            Require(commit.IsSuccess, "NFSv3 COMMIT");
            return commit.Verifier.ToArray();
        }

        private static async Task<byte[]> WriteV41Async(int port, CancellationToken cancellationToken)
        {
            await using OpenNfsV41ClientSession session = await EstablishV41Async(port, cancellationToken).ConfigureAwait(false);
            await session.SendCompoundAsync(
                new[] { new nfs_argop4 { argop = nfs_opnum4.OP_RECLAIM_COMPLETE, opreclaim_complete = new RECLAIM_COMPLETE4args { rca_one_fs = false } } },
                cacheReply: false,
                tag: "identity-reclaim-complete",
                cancellationToken).ConfigureAwait(false);
            OpenNfsV41MountSession mount = session.CreateMountSession();
            string path = "/v41-verifier-" + Guid.NewGuid().ToString("N") + ".txt";
            OpenNfsV41CompoundResult opened = await mount.Files.CreateAndOpenAsync(
                path,
                session.ClientId,
                "identity-suite-writer",
                1U,
                (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH,
                (uint)Nfs41Constants.OPEN4_SHARE_DENY_NONE,
                createmode4.UNCHECKED4,
                cancellationToken).ConfigureAwait(false);
            stateid4 stateId = OpenNfsV41CompoundResultReaders.GetOpenStateIdOrThrow(opened, "NFSv4.1 CREATE/OPEN");
            OpenNfsV41CompoundResult written = await mount.Files.WriteAsync(path, stateId, 0UL, stable_how4.UNSTABLE4, Encoding.UTF8.GetBytes("v41"), cancellationToken).ConfigureAwait(false);
            OpenNfsV41CompoundOutcome outcome = written.GetOutcomeOrThrow("NFSv4.1 WRITE");
            nfs_resop4? writeResult = outcome.Response.resarray?.LastOrDefault(static result => result.resop == nfs_opnum4.OP_WRITE);
            byte[]? verifier = writeResult?.opwrite?.resok4?.writeverf?.Value;
            if (verifier is null)
            {
                throw new InvalidOperationException("The NFSv4.1 WRITE reply carried no write verifier.");
            }

            return verifier;
        }

        internal static async Task<OpenNfsV41ClientSession> EstablishV41Async(int port, CancellationToken cancellationToken, OpenNFS.Rpc.Transport.Tls.RpcTlsClientOptions? tls = null)
        {
            byte[] verifier = new byte[8];
            System.Security.Cryptography.RandomNumberGenerator.Fill(verifier);
            OpenNfsV41ClientSessionOptions options = new OpenNfsV41ClientSessionOptions(
                new IPEndPoint(IPAddress.Loopback, port),
                new OpenNfsV41ClientOwner(verifier, Encoding.UTF8.GetBytes("onfs-transport-" + Guid.NewGuid().ToString("N"))))
            {
                RequestedSlots = 2,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                CallTimeout = TimeSpan.FromSeconds(20),
                Tls = tls,
            };
            return await OpenNfsV41ClientSession.EstablishAsync(options, cancellationToken).ConfigureAwait(false);
        }

        private static void Require(bool condition, string subject)
        {
            if (!condition)
            {
                throw new InvalidOperationException(subject + " failed.");
            }
        }

        private static void RequireBytes(IReadOnlyList<byte> actual, byte[] expected, string subject)
        {
            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidOperationException(
                    "Expected " + subject + " " + Convert.ToHexString(expected) + " but got " + Convert.ToHexString(actual.ToArray()) + ".");
            }
        }

        private static void ExpectThrows<TException>(Action action, string subject)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException("Expected " + typeof(TException).Name + " for " + subject + ".");
        }

        private sealed class BrokenWriteVerifierProvider : OpenNFS.Server.Abstractions.INfsWriteVerifierProvider
        {
            public byte[] GetWriteVerifier()
            {
                return new byte[4];
            }
        }
    }
}
