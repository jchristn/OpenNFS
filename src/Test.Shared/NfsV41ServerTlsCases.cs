namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 over RPC-with-TLS (RFC 9289): the host sees the TLS outcome and the client certificate in the caller
    /// context of every call made while serving an NFSv4.1 COMPOUND.
    /// </summary>
    internal static class NfsV41ServerTlsCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            string? tlsSkip = TlsTestCertificates.PlatformSkipReason;
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: NfsV41ServerSuites.SuiteId,
                    caseId: "Nfs41MutualTlsClientCertificateReachesCallerContext",
                    displayName: "RFC 9289: over mutual TLS the host sees NfsCallerContext Transport Tls, the client certificate and minor version 1 on NFSv4.1 calls; over cleartext Tcp and no certificate",
                    tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                    executeAsync: MutualTlsCallerContextAsync,
                    skipReason: tlsSkip),
            };
        }

        private static async Task MutualTlsCallerContextAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                enable41: true,
                tls: TlsTestCertificates.CreateServerOptions(RpcTlsClientCertificateMode.Required)).ConfigureAwait(false);
            RpcTlsClientOptions tls = TlsTestCertificates.CreateClientOptions(TlsTestCertificates.Client);
            await using (Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectTlsAsync(server.Application.Nfs41Port, tls, cancellationToken).ConfigureAwait(false))
            {
                await client.EstablishAsync("nfs41-tls-caller", cancellationToken).ConfigureAwait(false);
                COMPOUND4res looked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("hello.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
                Nfs41WireAssert.Final(looked, nfsstat4.NFS4_OK, "LOOKUP over mutual TLS");
            }

            NfsCallerContext[] callers = server.FileSystem.Callers.Where(static caller => caller.ProtocolVersion == 4).ToArray();
            Nfs41WireAssert.True(callers.Length > 0, "The file system saw no NFSv4 caller context.");
            foreach (NfsCallerContext caller in callers)
            {
                Nfs41WireAssert.True(
                    caller.Transport == NfsTransportKind.Tls
                        && caller.MinorVersion == 1
                        && caller.ClientCertificate is not null
                        && caller.ClientCertificate.Thumbprint == TlsTestCertificates.Client.Thumbprint,
                    "NFSv4.1 caller context over mutual TLS: transport " + caller.Transport + ", minor version " + caller.MinorVersion
                        + ", certificate " + (caller.ClientCertificate?.Subject ?? "(none)") + ".");
            }

            while (server.FileSystem.Callers.TryDequeue(out _))
            {
            }

            await using (Nfs41WireTestClient cleartext = await Nfs41WireTestClient.ConnectAsync(server.Application.Nfs41Port, cancellationToken).ConfigureAwait(false))
            {
                await cleartext.EstablishAsync("nfs41-cleartext-caller", cancellationToken).ConfigureAwait(false);
                COMPOUND4res looked = await cleartext.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("hello.txt")).ConfigureAwait(false);
                Nfs41WireAssert.Final(looked, nfsstat4.NFS4_OK, "LOOKUP over cleartext");
            }

            Nfs41WireAssert.True(
                !server.FileSystem.Callers.IsEmpty
                    && server.FileSystem.Callers.All(static caller => caller.Transport == NfsTransportKind.Tcp && caller.ClientCertificate is null),
                "Cleartext NFSv4.1 calls must report NfsTransportKind.Tcp and no client certificate.");
        }
    }
}
