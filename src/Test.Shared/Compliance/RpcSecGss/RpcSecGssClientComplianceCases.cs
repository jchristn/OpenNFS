namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Security.Kerberos;
    using Touchstone.Core;

    /// <summary>
    /// Client-side RPCSEC_GSS (RFC 2203) cases. OpenNfsClient's RPCSEC_GSS runtime is Kerberos-only, so the case runs
    /// only where the test process has a Kerberos realm: set <c>OPENNFS_COMPLIANCE_GSS_SPN</c> to the service principal
    /// the server's keytab holds (and have a ticket for a client principal).
    /// </summary>
    internal static class RpcSecGssClientComplianceCases
    {
        private const string SpnVariable = "OPENNFS_COMPLIANCE_GSS_SPN";

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(ComplianceProtocol.RpcSecGss, "ClientRunsKerberosContextAgainstOpenNfsServer",
                    "OpenNfsClient with WithRpcSecGssKerberos creates a context (INIT, CONTINUE_INIT), checks the seq_window MIC, pings MOUNT and NFSv3 with signed DATA headers, checks the reply MIC and destroys the context, against the OpenNFS server with OpenNfsKerberosMechanism (RFC 2203 5.2, 5.3, 5.4)",
                    new[] { "RPCSEC_GSS_INIT", "RPCSEC_GSS_CONTINUE_INIT", "RPCSEC_GSS_DATA", "RPCSEC_GSS_DESTROY" },
                    ClientAsync,
                    skipReason: SkipReason()),
            };
        }

        private static string? SkipReason()
        {
#if NET10_0_OR_GREATER
            return string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SpnVariable))
                ? "OpenNfsClient's RPCSEC_GSS runtime is Kerberos-only; set " + SpnVariable + " to the server principal of a Kerberos realm this process can use (with a client ticket and the server keytab) to run it."
                : null;
#else
            return "OpenNfsClient's RPCSEC_GSS runtime needs GSS_GetMIC and GSS_VerifyMIC, which .NET 8 NegotiateAuthentication does not expose; it runs on net10.0.";
#endif
        }

        private static async Task ClientAsync(CancellationToken cancellationToken)
        {
            string spn = Environment.GetEnvironmentVariable(SpnVariable)!;
            using OpenNfsKerberosMechanism mechanism = new OpenNfsKerberosMechanism(new OpenNfsKerberosMechanismOptions(spn));
            await using RpcSecGssComplianceServer server = await RpcSecGssComplianceServer.StartAsync(mechanism, cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = new OpenNfsClientBuilder()
                .WithPrimaryEndpoint("127.0.0.1", server.NfsPort)
                .WithMountPort(server.MountPort)
                .WithRpcSecGssKerberos(spn)
                .Build();
            await client.OpenAsync(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingMountV3Async(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingNfsV3Async(cancellationToken).ConfigureAwait(false);
        }
    }
}
