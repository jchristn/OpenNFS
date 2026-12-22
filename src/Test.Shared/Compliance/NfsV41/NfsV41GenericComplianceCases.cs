namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Table-driven NFSv4.1 cases that apply one rule to every operation the rule covers: NFS4ERR_OP_NOT_IN_SESSION
    /// without SEQUENCE (RFC 8881 2.10.6.4), NFS4ERR_BADXDR for undecodable arguments (15.1.1.1), NFS4ERR_NOFILEHANDLE
    /// without a current filehandle (15.1.2.8), NFS4ERR_RETRY_UNCACHED_REP on a retry of an uncached request
    /// (2.10.6.1.3), and NFS4ERR_NOTSUPP for the declined OPTIONAL and the MNI operations (Section 17). Each result must
    /// carry the operation's own number (15.2: OP_ILLEGAL only for undefined numbers).
    /// </summary>
    internal static class NfsV41GenericComplianceCases
    {
        private static readonly HashSet<string> _Sessionless = new HashSet<string>(StringComparer.Ordinal)
        {
            "EXCHANGE_ID", "CREATE_SESSION", "DESTROY_SESSION", "DESTROY_CLIENTID", "BIND_CONN_TO_SESSION",
        };

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            IReadOnlyList<ComplianceEntry> operations = Operations();
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            cases.Add(Build(
                "Generic.OpNotInSession",
                "RFC 8881 2.10.6.4, 15.2: every operation other than SEQUENCE and the sessionless ones, sent first without SEQUENCE, is NFS4ERR_OP_NOT_IN_SESSION in its own result",
                Select(operations, entry => !_Sessionless.Contains(entry.Name) && entry.Name != "SEQUENCE" && entry.Name != "ILLEGAL" && entry.Requirement != ComplianceRequirement.MustNotImplement),
                "NFS4ERR_OP_NOT_IN_SESSION",
                OpNotInSessionAsync));
            cases.Add(Build(
                "Generic.BadXdr",
                "RFC 8881 15.1.1.1, 16.2.3: every operation whose arguments are cut short is NFS4ERR_BADXDR in its own result, after the results of the operations before it",
                Select(operations, entry => entry.Name != "ILLEGAL" && NfsV41ComplianceSamples.EncodedArguments(entry.Name).Length > 4),
                "NFS4ERR_BADXDR",
                BadXdrAsync));
            cases.Add(Build(
                "Generic.NoFileHandle",
                "RFC 8881 15.1.2.8: every operation that needs a current filehandle is NFS4ERR_NOFILEHANDLE without one",
                Select(operations, entry => entry.Server == ComplianceImplementation.Implemented && Lists(entry, "NFS4ERR_NOFILEHANDLE")),
                "NFS4ERR_NOFILEHANDLE",
                NoFileHandleAsync));
            cases.Add(Build(
                "Generic.RetryUncachedRep",
                "RFC 8881 2.10.6.1.3: a retry of a request sent with sa_cachethis FALSE gets NFS4ERR_RETRY_UNCACHED_REP in the result of the operation after SEQUENCE, whatever that operation is",
                Select(operations, entry => entry.Name != "SEQUENCE" && entry.Name != "ILLEGAL" && Lists(entry, "NFS4ERR_RETRY_UNCACHED_REP")),
                "NFS4ERR_RETRY_UNCACHED_REP",
                RetryUncachedAsync));
            cases.Add(Build(
                "Generic.DeclinedOperationsNotSupp",
                "RFC 8881 Section 17: every OPTIONAL operation the server does not implement and every MNI operation is NFS4ERR_NOTSUPP in its own result, inside a session and (MNI) as the first operation",
                Select(operations, entry => entry.Server == ComplianceImplementation.Declined),
                "NFS4ERR_NOTSUPP",
                DeclinedAsync));
            return cases;
        }

        private static IReadOnlyList<ComplianceEntry> Operations()
        {
            List<ComplianceEntry> list = new List<ComplianceEntry>();
            IReadOnlyList<ComplianceEntry> all = NfsV41ComplianceCatalog.Create();
            for (int index = 0; index < all.Count; index++)
            {
                if (all[index].Kind == ComplianceEntryKind.Operation)
                {
                    list.Add(all[index]);
                }
            }

            return list;
        }

        private static List<ComplianceEntry> Select(IReadOnlyList<ComplianceEntry> entries, Func<ComplianceEntry, bool> predicate)
        {
            List<ComplianceEntry> selected = new List<ComplianceEntry>();
            for (int index = 0; index < entries.Count; index++)
            {
                if (predicate(entries[index]))
                {
                    selected.Add(entries[index]);
                }
            }

            return selected;
        }

        private static bool Lists(ComplianceEntry entry, string error)
        {
            for (int index = 0; index < entry.Errors.Count; index++)
            {
                if (string.Equals(entry.Errors[index], error, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return string.Equals(entry.DeclinedError, error, StringComparison.Ordinal);
        }

        private static TestCaseDescriptor Build(
            string caseId,
            string displayName,
            List<ComplianceEntry> entries,
            string error,
            Func<IReadOnlyList<ComplianceEntry>, CancellationToken, Task> body)
        {
            List<string> names = new List<string>();
            List<string> errors = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                names.Add(entries[index].Name);
                if (Lists(entries[index], error))
                {
                    errors.Add(entries[index].Name + ":" + error);
                }
            }

            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, names, cancellationToken => body(entries, cancellationToken), errors);
        }

        private static void Expect(List<string> failures, COMPOUND4res result, int index, ComplianceEntry entry, nfsstat4 expected, string label)
        {
            nfs_resop4[] results = result.resarray ?? Array.Empty<nfs_resop4>();
            if (results.Length != index + 1)
            {
                failures.Add(entry.Name + " (" + label + "): expected " + (index + 1) + " results, got " + results.Length + " (COMPOUND status " + result.status + ").");
                return;
            }

            nfs_resop4 last = results[index];
            nfsstat4 status = Nfs41WireTestClient.StatusOf(last);
            if (last.resop != NfsV41ComplianceSamples.Number(entry.Name) || status != expected || result.status != expected)
            {
                failures.Add(entry.Name + " (" + label + "): expected " + NfsV41ComplianceSamples.Number(entry.Name) + "=" + expected + ", got " + last.resop + "=" + status + " with COMPOUND status " + result.status + ".");
            }
        }

        private static async Task<COMPOUND4res?> TrySendAsync(List<string> failures, ComplianceEntry entry, Func<Task<COMPOUND4res>> send)
        {
            try
            {
                return await send().ConfigureAwait(false);
            }
            catch (InvalidOperationException exception)
            {
                failures.Add(entry.Name + ": " + exception.Message);
                return null;
            }
        }

        private static void ThrowIfAny(List<string> failures)
        {
            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }

        private static async Task OpNotInSessionAsync(IReadOnlyList<ComplianceEntry> entries, CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                COMPOUND4res? result = await TrySendAsync(failures, entries[index], () => harness.Client.SendAsync(new[] { NfsV41ComplianceSamples.Arguments(entries[index].Name) }, cancellationToken)).ConfigureAwait(false);
                if (result is not null)
                {
                    Expect(failures, result, 0, entries[index], nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "first operation without SEQUENCE");
                }
            }

            ThrowIfAny(failures);
        }

        private static async Task BadXdrAsync(IReadOnlyList<ComplianceEntry> entries, CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                ComplianceEntry entry = entries[index];
                if (entry.Name == "SEQUENCE")
                {
                    // A SEQUENCE that cannot be decoded is the first and only result.
                    byte[] sequence = NfsV41ComplianceSamples.EncodedArguments("SEQUENCE");
                    byte[] payload = Compound(sequence.AsSpan(0, sequence.Length - 4).ToArray(), 1);
                    COMPOUND4res first = Nfs41WireTestClient.Decode(await harness.Client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false));
                    Expect(failures, first, 0, entry, nfsstat4.NFS4ERR_BADXDR, "truncated SEQUENCE");
                    continue;
                }

                byte[] truncated = NfsV41ComplianceHarness.TruncatedCompound(harness.Client, NfsV41ComplianceSamples.Arguments(entry.Name));
                COMPOUND4res? result = await TrySendAsync(failures, entry, async () => Nfs41WireTestClient.Decode(await harness.Client.SendRawCompoundAsync(truncated, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
                if (result is null)
                {
                    continue;
                }

                Expect(failures, result, 1, entry, nfsstat4.NFS4ERR_BADXDR, "truncated arguments after SEQUENCE");
                if ((result.resarray?.Length ?? 0) > 0 && Nfs41WireTestClient.StatusOf(result.resarray![0]) != nfsstat4.NFS4_OK)
                {
                    failures.Add(entry.Name + ": SEQUENCE before the undecodable operation must succeed.");
                }
            }

            ThrowIfAny(failures);
        }

        private static byte[] Compound(byte[] operations, uint count)
        {
            OpenNFS.Rpc.Xdr.XdrWriter writer = new OpenNFS.Rpc.Xdr.XdrWriter();
            writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("generic"));
            writer.WriteUInt32(1U);
            writer.WriteUInt32(count);
            writer.WriteFixedOpaque(operations);
            return writer.ToArray();
        }

        private static async Task NoFileHandleAsync(IReadOnlyList<ComplianceEntry> entries, CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                COMPOUND4res? result = await TrySendAsync(failures, entries[index], () => harness.SendAsync(cancellationToken, NfsV41ComplianceSamples.Arguments(entries[index].Name))).ConfigureAwait(false);
                if (result is null)
                {
                    continue;
                }

                Expect(failures, result, 1, entries[index], nfsstat4.NFS4ERR_NOFILEHANDLE, "no current filehandle");
            }

            ThrowIfAny(failures);
        }

        private static async Task RetryUncachedAsync(IReadOnlyList<ComplianceEntry> entries, CancellationToken cancellationToken)
        {
            List<string> failures = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                // A fresh session per operation: the first execution of a sample operation may legitimately end the
                // session or client ID (DESTROY_SESSION, DESTROY_CLIENTID), which is not what this case is about.
                await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
                ComplianceEntry entry = entries[index];
                nfs_argop4 sequence = harness.Client.NextSequence(0, false);
                nfs_argop4 operation = NfsV41ComplianceSamples.Arguments(entry.Name);
                _ = await TrySendAsync(failures, entry, () => harness.Client.SendAsync(new[] { sequence, operation }, cancellationToken)).ConfigureAwait(false);
                COMPOUND4res? retry = await TrySendAsync(failures, entry, () => harness.Client.SendAsync(new[] { sequence, operation }, cancellationToken)).ConfigureAwait(false);
                if (retry is null)
                {
                    continue;
                }

                Expect(failures, retry, 1, entry, nfsstat4.NFS4ERR_RETRY_UNCACHED_REP, "retry of an uncached request");
            }

            ThrowIfAny(failures);
        }

        private static async Task DeclinedAsync(IReadOnlyList<ComplianceEntry> entries, CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            for (int index = 0; index < entries.Count; index++)
            {
                ComplianceEntry entry = entries[index];
                COMPOUND4res? result = await TrySendAsync(failures, entry, () => harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), NfsV41ComplianceSamples.Arguments(entry.Name))).ConfigureAwait(false);
                if (result is not null)
                {
                    Expect(failures, result, 2, entry, nfsstat4.NFS4ERR_NOTSUPP, "inside a session with a current filehandle");
                }

                if (entry.Requirement == ComplianceRequirement.MustNotImplement)
                {
                    COMPOUND4res? first = await TrySendAsync(failures, entry, () => harness.Client.SendAsync(new[] { NfsV41ComplianceSamples.Arguments(entry.Name) }, cancellationToken)).ConfigureAwait(false);
                    if (first is not null)
                    {
                        Expect(failures, first, 0, entry, nfsstat4.NFS4ERR_NOTSUPP, "as the first operation");
                    }
                }
            }

            ThrowIfAny(failures);
        }
    }
}
