namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using Touchstone.Core;

    /// <summary>
    /// Table-driven NFSv4.2 server cases: one per declined operation (must be exactly NFS4ERR_NOTSUPP in its own arm,
    /// RFC 7862 13), MNI operations outside a session, and one per REQUIRED operation the listener is missing (asserting
    /// the status the specification gives, skipped as a known violation).
    /// </summary>
    internal static class NfsV42ComplianceTableCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;

        private static readonly nfs_opnum4[] MustNotImplement = new[]
        {
            nfs_opnum4.OP_OPEN_CONFIRM, nfs_opnum4.OP_RENEW, nfs_opnum4.OP_SETCLIENTID, nfs_opnum4.OP_SETCLIENTID_CONFIRM,
            nfs_opnum4.OP_RELEASE_LOCKOWNER, nfs_opnum4.OP_GETDEVICELIST,
        };

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            IReadOnlyList<Nfs42ComplianceProbe> declined = Nfs42ComplianceProbes.CreateDeclined();
            for (int index = 0; index < declined.Count; index++)
            {
                Nfs42ComplianceProbe probe = declined[index];
                cases.Add(ComplianceCases.Server(
                    Protocol,
                    "Server.Declined." + probe.Name,
                    probe.Name + " is not offered: NFS4ERR_NOTSUPP in the " + probe.Name + " arm, ending the COMPOUND (" + probe.Specification + ")",
                    new[] { probe.Name },
                    token => RunProbeAsync(probe, token),
                    new[] { probe.Name + ":NFS4ERR_NOTSUPP" }));
            }

            List<string> mniNames = new List<string>();
            List<string> mniErrors = new List<string>();
            for (int index = 0; index < MustNotImplement.Length; index++)
            {
                string name = MustNotImplement[index].ToString().Substring(3);
                mniNames.Add(name);
                mniErrors.Add(name + ":NFS4ERR_NOTSUPP");
            }

            cases.Add(ComplianceCases.Server(Protocol, "Server.MustNotImplement.OutsideSession", "The MNI operations get NFS4ERR_NOTSUPP, not NFS4ERR_OP_NOT_IN_SESSION, as the first operation of a COMPOUND (RFC 7862 13, RFC 8881 2.10.6.1.3, 15.2)", mniNames, MustNotImplementOutsideSessionAsync, mniErrors));

            IReadOnlyList<Nfs42ComplianceProbe> missing = Nfs42ComplianceProbes.CreateMissing();
            for (int index = 0; index < missing.Count; index++)
            {
                Nfs42ComplianceProbe probe = missing[index];
                List<string> errors = new List<string>();
                for (int status = 0; status < probe.Expected.Count; status++)
                {
                    if (probe.Expected[status] != nfsstat4.NFS4_OK)
                    {
                        errors.Add(probe.Name + ":" + probe.Expected[status]);
                    }
                }

                cases.Add(ComplianceCases.Server(
                    Protocol,
                    "Server.Required." + probe.Name,
                    probe.Name + " is REQUIRED (RFC 7862 Table 5): the request gets " + Describe(probe.Expected) + " (" + probe.Specification + ")",
                    new[] { probe.Name },
                    token => RunProbeAsync(probe, token),
                    errors,
                    skipReason: "Known violation: " + probe.Name + " is REQUIRED (RFC 7862 Table 5) but the NFSv4.2 listener does not dispatch it and answers NFS4ERR_NOTSUPP."));
            }
        }

        /// <summary>
        /// Runs a probe against a fresh fixture with host capabilities.
        /// </summary>
        /// <param name="probe">The probe.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task.</returns>
        internal static Task RunProbeAsync(Nfs42ComplianceProbe probe, CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                IReadOnlyList<byte[]> operations = probe.Build(fixture.Context);
                COMPOUND4res result = await fixture.Client.SendEncodedInSessionAsync(operations, token).ConfigureAwait(false);
                nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
                Nfs42ComplianceAssert.Equal(operations.Count + 1, results.Length, probe.Name + ": every operation before it succeeds and its result is last (RFC 8881 16.2.3).");
                nfs_resop4 last = results[results.Length - 1];
                Nfs42ComplianceAssert.Equal(probe.Operation, last.resop ?? nfs_opnum4.OP_ILLEGAL, probe.Name + ": the result is the " + probe.Name + " arm (RFC 8881 15.2).");
                nfsstat4 status = Nfs42ComplianceStatus.Of(last);
                bool allowed = false;
                for (int index = 0; index < probe.Expected.Count; index++)
                {
                    allowed |= probe.Expected[index] == status;
                }

                Nfs42ComplianceAssert.True(allowed, probe.Name + ": expected " + Describe(probe.Expected) + ", got " + status + " (" + probe.Specification + ").");
                Nfs42ComplianceAssert.Equal(status, result.status ?? nfsstat4.NFS4ERR_SERVERFAULT, probe.Name + ": the COMPOUND status is that of the last result (RFC 8881 16.2.3).");
            }, cancellationToken);
        }

        private static Task MustNotImplementOutsideSessionAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                IReadOnlyList<Nfs42ComplianceProbe> declined = Nfs42ComplianceProbes.CreateDeclined();
                for (int index = 0; index < declined.Count; index++)
                {
                    Nfs42ComplianceProbe probe = declined[index];
                    if (Array.IndexOf(MustNotImplement, probe.Operation) < 0)
                    {
                        continue;
                    }

                    IReadOnlyList<byte[]> operations = probe.Build(fixture.Context);
                    byte[] operation = operations[operations.Count - 1];
                    COMPOUND4res result = await fixture.Client.SendEncodedAsync(new[] { operation }, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, probe.Operation, nfsstat4.NFS4ERR_NOTSUPP, "RFC 7862 13, " + probe.Name + " as the first operation");
                }
            }, cancellationToken);
        }

        private static string Describe(IReadOnlyList<nfsstat4> statuses)
        {
            return string.Join(" or ", statuses);
        }
    }
}
