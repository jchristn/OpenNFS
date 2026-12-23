namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using Touchstone.Core;

    /// <summary>
    /// Runs a compliance case body against a fresh <see cref="Nfs40ComplianceServer"/> with a connected
    /// <see cref="Nfs40ComplianceClient"/> that holds a confirmed client ID, and builds NFSv4.0 case descriptors.
    /// </summary>
    internal static class Nfs40ComplianceRun
    {
        internal static async Task WithServerAsync(
            Func<Nfs40ComplianceServer, Nfs40ComplianceClient, CancellationToken, Task> body,
            CancellationToken cancellationToken,
            INfsDelegations? delegations = null,
            bool establish = true)
        {
            ArgumentNullException.ThrowIfNull(body);
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.Start(delegations);
            await using Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            if (establish)
            {
                _ = await client.EstablishAsync("onfs-comp-v40-" + Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false);
            }

            await body(server, client, cancellationToken).ConfigureAwait(false);
        }

        internal static TestCaseDescriptor Server(
            string caseId,
            string displayName,
            string[] entries,
            string[] errors,
            Func<Nfs40ComplianceServer, Nfs40ComplianceClient, CancellationToken, Task> body)
        {
            return ComplianceCases.Server(
                ComplianceProtocol.NfsV40,
                caseId,
                displayName,
                entries,
                cancellationToken => WithServerAsync(body, cancellationToken),
                errors.Length == 0 ? null : errors);
        }

        internal static TestCaseDescriptor ServerRaw(
            string caseId,
            string displayName,
            string[] entries,
            string[] errors,
            Func<CancellationToken, Task> body,
            string? skipReason = null)
        {
            return ComplianceCases.Server(
                ComplianceProtocol.NfsV40,
                caseId,
                displayName,
                entries,
                body,
                errors.Length == 0 ? null : errors,
                skipReason: skipReason);
        }

        internal static string[] Names(params string[] values)
        {
            return values;
        }

        internal static IReadOnlyList<string> None => Array.Empty<string>();
    }
}
