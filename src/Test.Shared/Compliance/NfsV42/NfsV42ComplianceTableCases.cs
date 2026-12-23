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
    /// RFC 7862 13), MNI operations outside a session, one per REQUIRED operation (asserting the status the
    /// specification gives), positive and negative scenarios of the OPTIONAL and RECOMMENDED NFSv4.1 operations the
    /// server implements, and NFS4ERR_NOFILEHANDLE for every operation that needs a current filehandle.
    /// </summary>
    internal static class NfsV42ComplianceTableCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;

        /// <summary>
        /// The operations RFC 7862 Section 13 marks MNI whose only error in RFC 8881 Section 15.2 is NFS4ERR_NOTSUPP (they
        /// were MNI in NFSv4.1 already), so they get it even as the first operation of a COMPOUND.
        /// </summary>
        private static readonly nfs_opnum4[] MustNotImplement = new[]
        {
            nfs_opnum4.OP_OPEN_CONFIRM, nfs_opnum4.OP_RENEW, nfs_opnum4.OP_SETCLIENTID, nfs_opnum4.OP_SETCLIENTID_CONFIRM,
            nfs_opnum4.OP_RELEASE_LOCKOWNER,
        };

        /// <summary>
        /// The operations that use the current (or saved) filehandle, each sent with none set (RFC 8881 15.1.2.5).
        /// </summary>
        private static readonly string[] NeedFileHandle = new[]
        {
            "ACCESS", "CLOSE", "COMMIT", "CREATE", "DELEGRETURN", "GETATTR", "GETFH", "LINK", "LOCK", "LOCKT", "LOCKU",
            "LOOKUPP", "NVERIFY", "OPEN", "OPEN_DOWNGRADE", "READ", "READDIR", "READLINK", "REMOVE", "RENAME", "RESTOREFH",
            "SECINFO", "SECINFO_NO_NAME", "SETATTR", "VERIFY", "WRITE",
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

            mniNames.Add("GETDEVICELIST");
            mniErrors.Add("GETDEVICELIST:NFS4ERR_OP_NOT_IN_SESSION");
            cases.Add(ComplianceCases.Server(
                Protocol,
                "Server.MustNotImplement.OutsideSession",
                "As the first operation of a COMPOUND, OPEN_CONFIRM, RENEW, SETCLIENTID, SETCLIENTID_CONFIRM and RELEASE_LOCKOWNER get NFS4ERR_NOTSUPP (their only error, RFC 8881 15.2) and GETDEVICELIST gets NFS4ERR_OP_NOT_IN_SESSION (RFC 8881 18.46.3, 15.2; RFC 7862 11.2, 13)",
                mniNames,
                MustNotImplementOutsideSessionAsync,
                mniErrors));

            IReadOnlyList<Nfs42ComplianceProbe> required = Nfs42ComplianceProbes.CreateRequired();
            for (int index = 0; index < required.Count; index++)
            {
                Nfs42ComplianceProbe probe = required[index];
                cases.Add(ComplianceCases.Server(
                    Protocol,
                    "Server.Required." + probe.Name,
                    probe.Name + " is REQUIRED (RFC 7862 Table 5): the request gets " + Describe(probe.Expected) + " (" + probe.Specification + ")",
                    new[] { probe.Name },
                    token => RunProbeAsync(probe, token),
                    Errors(probe)));
            }

            IReadOnlyList<Nfs42ComplianceProbe> implemented = Nfs42ComplianceProbes.CreateImplemented();
            for (int index = 0; index < implemented.Count; index++)
            {
                Nfs42ComplianceProbe probe = implemented[index];
                cases.Add(ComplianceCases.Server(
                    Protocol,
                    "Server.Implemented." + probe.Name + "." + probe.Scenario,
                    probe.Description + " (" + probe.Specification + ")",
                    new[] { probe.Name },
                    token => RunProbeAsync(probe, token),
                    Errors(probe)));
            }

            List<string> noFileHandleErrors = new List<string>();
            for (int index = 0; index < NeedFileHandle.Length; index++)
            {
                noFileHandleErrors.Add(NeedFileHandle[index] + ":NFS4ERR_NOFILEHANDLE");
            }

            cases.Add(ComplianceCases.Server(
                Protocol,
                "Server.NoFileHandle",
                "Every operation that uses the current or saved filehandle gets NFS4ERR_NOFILEHANDLE in its own arm when none is set (RFC 8881 15.1.2.5, 15.2, 16.2.3)",
                NeedFileHandle,
                NoFileHandleAsync,
                noFileHandleErrors));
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
                    nfsstat4 expected;
                    string specification;
                    if (Array.IndexOf(MustNotImplement, probe.Operation) >= 0)
                    {
                        // RFC 8881 15.2 lists NFS4ERR_NOTSUPP as the only error of the operations NFSv4.1 already made MNI.
                        expected = nfsstat4.NFS4ERR_NOTSUPP;
                        specification = "RFC 7862 13, RFC 8881 15.2, ";
                    }
                    else if (probe.Operation == nfs_opnum4.OP_GETDEVICELIST)
                    {
                        // GETDEVICELIST is MNI in NFSv4.2 only (RFC 7862 13, 14.2.4), and RFC 7862 11.2 takes its errors from
                        // RFC 8881 15.2, which lists NFS4ERR_OP_NOT_IN_SESSION; RFC 8881 18.46.3 says an operation other
                        // than SEQUENCE and the session operations at the start of a COMPOUND MUST yield that error.
                        expected = nfsstat4.NFS4ERR_OP_NOT_IN_SESSION;
                        specification = "RFC 8881 18.46.3, 15.2, RFC 7862 11.2, ";
                    }
                    else
                    {
                        continue;
                    }

                    IReadOnlyList<byte[]> operations = probe.Build(fixture.Context);
                    byte[] operation = operations[operations.Count - 1];
                    COMPOUND4res result = await fixture.Client.SendEncodedAsync(new[] { operation }, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, probe.Operation, expected, specification + probe.Name + " as the first operation");
                }
            }, cancellationToken);
        }

        private static Task NoFileHandleAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                for (int index = 0; index < NeedFileHandle.Length; index++)
                {
                    Nfs42ComplianceProbe probe = FindProbe(NeedFileHandle[index]);
                    IReadOnlyList<byte[]> operations = probe.Build(fixture.Context);
                    byte[] operation = operations[operations.Count - 1];
                    COMPOUND4res result = await fixture.Client.SendEncodedInSessionAsync(new[] { operation }, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 2, probe.Operation, nfsstat4.NFS4ERR_NOFILEHANDLE, "RFC 8881 15.1.2.5, " + probe.Name + " with no filehandle set");
                }
            }, cancellationToken);
        }

        private static Nfs42ComplianceProbe FindProbe(string name)
        {
            List<Nfs42ComplianceProbe> probes = new List<Nfs42ComplianceProbe>(Nfs42ComplianceProbes.CreateRequired());
            probes.AddRange(Nfs42ComplianceProbes.CreateImplemented());
            for (int index = 0; index < probes.Count; index++)
            {
                if (string.Equals(probes[index].Name, name, StringComparison.Ordinal))
                {
                    return probes[index];
                }
            }

            throw new InvalidOperationException("No probe for " + name + ".");
        }

        private static List<string> Errors(Nfs42ComplianceProbe probe)
        {
            List<string> errors = new List<string>();
            for (int status = 0; status < probe.Expected.Count; status++)
            {
                if (probe.Expected[status] != nfsstat4.NFS4_OK)
                {
                    errors.Add(probe.Name + ":" + probe.Expected[status]);
                }
            }

            return errors;
        }

        private static string Describe(IReadOnlyList<nfsstat4> statuses)
        {
            return string.Join(" or ", statuses);
        }
    }
}
