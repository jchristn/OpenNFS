namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// The inventory guard: fails when a catalog entry the server handles (implemented, declined or missing) or the
    /// client implements has no compliance case, when an entry with a procedure or operation number has no XDR
    /// round-trip case, when a compliance case names no catalog entry or names one that does not exist, when an
    /// existing case the catalog maps is gone, and when docs/compliance-matrix.md is out of date.
    /// </summary>
    internal static class ComplianceInventoryCases
    {
        /// <summary>Environment variable that makes <c>MatrixDocumentIsCurrent</c> rewrite the document instead of failing.</summary>
        internal const string WriteMatrixVariable = "OPENNFS_WRITE_COMPLIANCE_MATRIX";

        /// <summary>
        /// Creates the guard cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Create("CatalogIsWellFormed", "Every catalog entry has a unique id and number, declined entries name their error, missing entries say why, and every protocol has entries", CheckCatalogAsync),
                Create("EveryServerEntryHasACase", "Every catalog entry the server implements, declines or is missing has at least one server compliance case", CheckServerCoverageAsync),
                Create("EveryClientEntryHasACase", "Every catalog entry OpenNFS.Client implements has at least one client compliance case", CheckClientCoverageAsync),
                Create("EveryNumberedEntryHasAnXdrCase", "Every procedure, operation and callback has an XDR round-trip case for its argument and result types", CheckXdrCoverageAsync),
                Create("EveryCaseReferencesTheCatalog", "Every compliance case names at least one catalog entry, and every entry and error it names exists", CheckCaseReferencesAsync),
                Create("ExistingCasesExist", "Every existing case the catalog maps to an entry is still in the shared catalog", CheckExistingCasesAsync),
                Create("MatrixDocumentIsCurrent", "docs/compliance-matrix.md matches the catalog and the compliance cases", CheckMatrixAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> executeAsync)
        {
            return new TestCaseDescriptor(
                suiteId: ComplianceProtocols.InventorySuiteId,
                caseId: caseId,
                displayName: displayName,
                executeAsync: executeAsync,
                tags: new List<string> { ComplianceProtocols.ComplianceTag, TestCategories.Unit, TestCategories.Automated });
        }

        private static ComplianceCoverage ReadCoverage()
        {
            return ComplianceCoverage.Read(ComplianceSuites.CreateAll());
        }

        private static Task CheckCatalogAsync(CancellationToken cancellationToken)
        {
            List<string> problems = new List<string>();
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> numbers = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                if (!ids.Add(entry.Id))
                {
                    problems.Add(entry.Id + ": duplicate id.");
                }

                if (entry.Number.HasValue && !numbers.Add(entry.Protocol + "/" + entry.Kind + "/" + entry.Number.Value))
                {
                    problems.Add(entry.Id + ": another " + entry.Kind + " of " + entry.Protocol + " has number " + entry.Number.Value + ".");
                }

                if (entry.Kind != ComplianceEntryKind.Behavior && !entry.Number.HasValue)
                {
                    problems.Add(entry.Id + ": procedures, operations and callbacks need their number.");
                }

                bool declined = entry.Server == ComplianceImplementation.Declined || entry.Client == ComplianceImplementation.Declined;
                if (declined && string.IsNullOrWhiteSpace(entry.DeclinedError))
                {
                    problems.Add(entry.Id + ": a declined entry names the error it is answered with.");
                }

                bool missing = entry.Server == ComplianceImplementation.Missing || entry.Client == ComplianceImplementation.Missing;
                if (missing && string.IsNullOrWhiteSpace(entry.Notes))
                {
                    problems.Add(entry.Id + ": a missing entry says why in its notes.");
                }

                if (entry.Requirement == ComplianceRequirement.MustNotImplement && entry.Server == ComplianceImplementation.Implemented)
                {
                    problems.Add(entry.Id + ": the entry is MNI but the server is marked as implementing it.");
                }
            }

            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                if (ComplianceCatalog.GetEntries(ComplianceProtocols.All[index]).Count == 0)
                {
                    problems.Add(ComplianceProtocols.GetPrefix(ComplianceProtocols.All[index]) + ": the protocol has no catalog entries.");
                }
            }

            ThrowIfAny("The compliance catalog is malformed", problems);
            return Task.CompletedTask;
        }

        private static Task CheckServerCoverageAsync(CancellationToken cancellationToken)
        {
            ComplianceCoverage coverage = ReadCoverage();
            List<string> problems = new List<string>();
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                if (entry.ServerNeedsCase && coverage.GetServerCases(entry.Id).Count == 0)
                {
                    problems.Add(entry.Id + " (" + entry.Server + ") has no server compliance case.");
                }
            }

            ThrowIfAny("Catalog entries without a server compliance case", problems);
            return Task.CompletedTask;
        }

        private static Task CheckClientCoverageAsync(CancellationToken cancellationToken)
        {
            ComplianceCoverage coverage = ReadCoverage();
            List<string> problems = new List<string>();
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                if (entry.ClientNeedsCase && coverage.GetClientCases(entry.Id).Count == 0)
                {
                    problems.Add(entry.Id + " has no client compliance case.");
                }
            }

            ThrowIfAny("Catalog entries OpenNFS.Client implements without a client compliance case", problems);
            return Task.CompletedTask;
        }

        private static Task CheckXdrCoverageAsync(CancellationToken cancellationToken)
        {
            ComplianceCoverage coverage = ReadCoverage();
            List<string> problems = new List<string>();
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                if (entry.Kind != ComplianceEntryKind.Behavior && coverage.GetXdrCases(entry.Id).Count == 0)
                {
                    problems.Add(entry.Id + " has no XDR round-trip case.");
                }
            }

            ThrowIfAny("Catalog entries without an XDR round-trip case", problems);
            return Task.CompletedTask;
        }

        private static Task CheckCaseReferencesAsync(CancellationToken cancellationToken)
        {
            ComplianceCoverage coverage = ReadCoverage();
            ThrowIfAny("Compliance cases with bad catalog references", coverage.Problems);
            return Task.CompletedTask;
        }

        private static Task CheckExistingCasesAsync(CancellationToken cancellationToken)
        {
            HashSet<string> testIds = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<TestSuiteDescriptor> suites = OpenNfsSuites.All;
            for (int suiteIndex = 0; suiteIndex < suites.Count; suiteIndex++)
            {
                for (int caseIndex = 0; caseIndex < suites[suiteIndex].Cases.Count; caseIndex++)
                {
                    testIds.Add(suites[suiteIndex].Cases[caseIndex].TestId);
                }
            }

            List<string> problems = new List<string>();
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                for (int caseIndex = 0; caseIndex < entry.ExistingCases.Count; caseIndex++)
                {
                    if (!testIds.Contains(entry.ExistingCases[caseIndex]))
                    {
                        problems.Add(entry.Id + " maps '" + entry.ExistingCases[caseIndex] + "', which is not in the shared catalog.");
                    }
                }
            }

            ThrowIfAny("Existing cases mapped by the compliance catalog are missing", problems);
            return Task.CompletedTask;
        }

        private static async Task CheckMatrixAsync(CancellationToken cancellationToken)
        {
            string expected = ComplianceMatrixRenderer.Render(ReadCoverage());
            string path = Path.Combine(RepositoryPaths.GetRepositoryRoot(), ComplianceMatrixRenderer.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (string.Equals(Environment.GetEnvironmentVariable(WriteMatrixVariable), "1", StringComparison.Ordinal))
            {
                await File.WriteAllTextAsync(path, expected, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                return;
            }

            string actual = File.Exists(path)
                ? (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Replace("\r\n", "\n", StringComparison.Ordinal)
                : string.Empty;
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    ComplianceMatrixRenderer.RelativePath + " is out of date with the compliance catalog and cases. Regenerate it with "
                    + WriteMatrixVariable + "=1 dotnet run --project src/Test.Automated -c Release -f net10.0 -- --test "
                    + ComplianceProtocols.InventorySuiteId + ".MatrixDocumentIsCurrent" + FirstDifference(expected, actual));
            }
        }

        private static string FirstDifference(string expected, string actual)
        {
            string[] expectedLines = expected.Split('\n');
            string[] actualLines = actual.Split('\n');
            int count = Math.Min(expectedLines.Length, actualLines.Length);
            for (int index = 0; index < count; index++)
            {
                if (!string.Equals(expectedLines[index], actualLines[index], StringComparison.Ordinal))
                {
                    return Environment.NewLine + "First difference at line " + (index + 1) + ":" + Environment.NewLine
                        + "expected: " + expectedLines[index] + Environment.NewLine + "actual:   " + actualLines[index];
                }
            }

            return Environment.NewLine + "The documents differ in length (" + expectedLines.Length + " and " + actualLines.Length + " lines).";
        }

        private static void ThrowIfAny(string title, IReadOnlyList<string> problems)
        {
            if (problems.Count == 0)
            {
                return;
            }

            StringBuilder builder = new StringBuilder();
            builder.Append(title).Append(" (").Append(problems.Count).Append("):");
            for (int index = 0; index < problems.Count; index++)
            {
                builder.Append(Environment.NewLine).Append("  ").Append(problems[index]);
            }

            throw new InvalidOperationException(builder.ToString());
        }
    }
}
