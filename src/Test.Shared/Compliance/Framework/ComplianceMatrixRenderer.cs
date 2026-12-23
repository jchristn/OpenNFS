namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Renders docs/compliance-matrix.md from the catalog and the case coverage. The output is deterministic
    /// (no dates), so the inventory guard can compare it with the checked-in file.
    /// </summary>
    internal static class ComplianceMatrixRenderer
    {
        /// <summary>Path of the rendered document, relative to the repository root.</summary>
        internal const string RelativePath = "docs/compliance-matrix.md";

        /// <summary>
        /// Renders the document.
        /// </summary>
        /// <param name="coverage">Case coverage of the compliance suites.</param>
        /// <returns>The Markdown text, with '\n' line endings.</returns>
        internal static string Render(ComplianceCoverage coverage)
        {
            ArgumentNullException.ThrowIfNull(coverage);
            StringBuilder builder = new StringBuilder();
            Line(builder, "# Compliance matrix");
            Line(builder, string.Empty);
            Line(builder, "Every procedure, operation, callback and protocol rule of each protocol version OpenNFS serves, with its server-side");
            Line(builder, "requirement level, the errors its specification lists, how the OpenNFS server and `OpenNFS.Client` handle it, and the");
            Line(builder, "Touchstone cases that test it. This file is generated from the catalog in `src/Test.Shared/Compliance` (one");
            Line(builder, "`*ComplianceCatalog.cs` per protocol version) and the tags of the `Compliance-*` suites; do not edit it by hand.");
            Line(builder, "`Compliance-Inventory.MatrixDocumentIsCurrent` fails when it is out of date. To regenerate it:");
            Line(builder, string.Empty);
            Line(builder, "```");
            Line(builder, "OPENNFS_WRITE_COMPLIANCE_MATRIX=1 dotnet run --project src/Test.Automated -c Release -f net10.0 -- --test Compliance-Inventory.MatrixDocumentIsCurrent");
            Line(builder, "```");
            Line(builder, string.Empty);
            Line(builder, "Levels: `REQ`, `REC`, `OPT` and `MNI` are RFC 8881 Section 17 and RFC 7862 Section 13 for NFSv4.1 and NFSv4.2. NFSv3,");
            Line(builder, "MOUNT, NLM, NSM, rpcbind and NFSv4.0 procedures are `REQ` unless their specification lets a server decline them.");
            Line(builder, "Server and client: `yes` implemented; `declined (ERR)` not implemented and answered with the error the specification");
            Line(builder, "names; `MISSING` required but not implemented (a known violation, listed at the end); `-` does not apply.");
            Line(builder, "Cases: `S` server wire cases, `C` client cases, `X` XDR round-trip cases. Errors: spec-listed errors a server case");
            Line(builder, "drives the server to return, out of those listed. `(skipped)` marks a case skipped on every host because it records a");
            Line(builder, "known violation or gap; a case the host cannot run (no Docker, no TLS 1.3, no Unix permission bits, no Kerberos KDC)");
            Line(builder, "reports Skipped with its reason in the test run and is not marked here, so this file is the same on every host.");
            Line(builder, string.Empty);

            RenderSummary(builder, coverage);
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                RenderProtocol(builder, coverage, ComplianceProtocols.All[index]);
            }

            RenderViolations(builder);
            return builder.ToString();
        }

        private static void RenderSummary(StringBuilder builder, ComplianceCoverage coverage)
        {
            Line(builder, "## Summary");
            Line(builder, string.Empty);
            Line(builder, "| Protocol | Suite | Entries | Server implemented | Declined | Missing | Server entries with a case | Client implemented | Client entries with a case | Entries with XDR cases | Conformance runs |");
            Line(builder, "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                ComplianceProtocol protocol = ComplianceProtocols.All[index];
                IReadOnlyList<ComplianceEntry> entries = ComplianceCatalog.GetEntries(protocol);
                int implemented = 0;
                int declined = 0;
                int missing = 0;
                int serverCovered = 0;
                int clientImplemented = 0;
                int clientCovered = 0;
                int xdrCovered = 0;
                for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
                {
                    ComplianceEntry entry = entries[entryIndex];
                    implemented += entry.Server == ComplianceImplementation.Implemented ? 1 : 0;
                    declined += entry.Server == ComplianceImplementation.Declined ? 1 : 0;
                    missing += entry.Server == ComplianceImplementation.Missing ? 1 : 0;
                    serverCovered += entry.ServerNeedsCase && coverage.GetServerCases(entry.Id).Count > 0 ? 1 : 0;
                    clientImplemented += entry.Client == ComplianceImplementation.Implemented ? 1 : 0;
                    clientCovered += entry.ClientNeedsCase && coverage.GetClientCases(entry.Id).Count > 0 ? 1 : 0;
                    xdrCovered += coverage.GetXdrCases(entry.Id).Count > 0 ? 1 : 0;
                }

                Line(builder, string.Format(
                    CultureInfo.InvariantCulture,
                    "| {0} | `{1}` | {2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} |",
                    ComplianceProtocols.GetTitle(protocol),
                    ComplianceProtocols.GetSuiteId(protocol),
                    entries.Count,
                    implemented,
                    declined,
                    missing,
                    serverCovered,
                    clientImplemented,
                    clientCovered,
                    xdrCovered,
                    coverage.GetProtocolCases(protocol).Count));
            }

            Line(builder, string.Empty);
        }

        private static void RenderProtocol(StringBuilder builder, ComplianceCoverage coverage, ComplianceProtocol protocol)
        {
            IReadOnlyList<ComplianceEntry> entries = ComplianceCatalog.GetEntries(protocol);
            Line(builder, "## " + ComplianceProtocols.GetTitle(protocol));
            Line(builder, string.Empty);
            Line(builder, "Suite `" + ComplianceProtocols.GetSuiteId(protocol) + "`.");
            IReadOnlyList<string> runs = coverage.GetProtocolCases(protocol);
            if (runs.Count > 0)
            {
                Line(builder, "Conformance runs: " + Join(runs) + ".");
            }

            Line(builder, string.Empty);
            if (entries.Count == 0)
            {
                Line(builder, "No entries.");
                Line(builder, string.Empty);
                return;
            }

            Line(builder, "| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |");
            Line(builder, "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            for (int index = 0; index < entries.Count; index++)
            {
                ComplianceEntry entry = entries[index];
                int tested = 0;
                for (int errorIndex = 0; errorIndex < entry.Errors.Count; errorIndex++)
                {
                    tested += coverage.IsErrorTested(entry.Id, entry.Errors[errorIndex]) ? 1 : 0;
                }

                Line(builder, string.Format(
                    CultureInfo.InvariantCulture,
                    "| `{0}` | {1} | {2} | {3} | {4} | {5} | {6} | {7}/{8}/{9} | {10}/{11} | {12} |",
                    entry.Name,
                    entry.Number.HasValue ? entry.Number.Value.ToString(CultureInfo.InvariantCulture) : "-",
                    DescribeKind(entry.Kind),
                    DescribeRequirement(entry.Requirement),
                    entry.Specification,
                    DescribeImplementation(entry.Server, entry.DeclinedError),
                    DescribeImplementation(entry.Client, entry.DeclinedError),
                    coverage.GetServerCases(entry.Id).Count,
                    coverage.GetClientCases(entry.Id).Count,
                    coverage.GetXdrCases(entry.Id).Count,
                    tested,
                    entry.Errors.Count,
                    entry.ExistingCases.Count == 0 ? "-" : Join(entry.ExistingCases)));
            }

            Line(builder, string.Empty);
            Line(builder, "<details><summary>Cases and errors per entry</summary>");
            Line(builder, string.Empty);
            for (int index = 0; index < entries.Count; index++)
            {
                ComplianceEntry entry = entries[index];
                Line(builder, "- `" + entry.Id + "`");
                AppendList(builder, "server cases", coverage.GetServerCases(entry.Id), coverage);
                AppendList(builder, "client cases", coverage.GetClientCases(entry.Id), coverage);
                AppendList(builder, "XDR cases", coverage.GetXdrCases(entry.Id), coverage);
                if (entry.Errors.Count > 0)
                {
                    List<string> errors = new List<string>();
                    for (int errorIndex = 0; errorIndex < entry.Errors.Count; errorIndex++)
                    {
                        string error = entry.Errors[errorIndex];
                        errors.Add(coverage.IsErrorTested(entry.Id, error) ? "`" + error + "` (tested)" : "`" + error + "`");
                    }

                    Line(builder, "  - errors: " + string.Join(", ", errors));
                }

                if (!string.IsNullOrWhiteSpace(entry.Notes))
                {
                    Line(builder, "  - notes: " + entry.Notes);
                }
            }

            Line(builder, string.Empty);
            Line(builder, "</details>");
            Line(builder, string.Empty);
        }

        private static void RenderViolations(StringBuilder builder)
        {
            Line(builder, "## Known violations");
            Line(builder, string.Empty);
            int count = 0;
            IReadOnlyList<ComplianceEntry> all = ComplianceCatalog.All;
            for (int index = 0; index < all.Count; index++)
            {
                ComplianceEntry entry = all[index];
                if (entry.Server == ComplianceImplementation.Missing || entry.Client == ComplianceImplementation.Missing)
                {
                    count++;
                    Line(builder, "- `" + entry.Id + "` (" + entry.Specification + ", " + DescribeRequirement(entry.Requirement) + "): " + (entry.Notes ?? "not implemented."));
                }
            }

            if (count == 0)
            {
                Line(builder, "None.");
            }
        }

        private static void AppendList(StringBuilder builder, string title, IReadOnlyList<string> testIds, ComplianceCoverage coverage)
        {
            if (testIds.Count == 0)
            {
                return;
            }

            List<string> rendered = new List<string>();
            for (int index = 0; index < testIds.Count; index++)
            {
                rendered.Add("`" + testIds[index] + "`" + (coverage.IsSkipped(testIds[index]) ? " (skipped)" : string.Empty));
            }

            Line(builder, "  - " + title + ": " + string.Join(", ", rendered));
        }

        private static string Join(IReadOnlyList<string> values)
        {
            List<string> quoted = new List<string>();
            for (int index = 0; index < values.Count; index++)
            {
                quoted.Add("`" + values[index] + "`");
            }

            return string.Join(", ", quoted);
        }

        private static string DescribeKind(ComplianceEntryKind kind)
        {
            switch (kind)
            {
                case ComplianceEntryKind.Procedure: return "procedure";
                case ComplianceEntryKind.Operation: return "operation";
                case ComplianceEntryKind.CallbackOperation: return "callback operation";
                case ComplianceEntryKind.CallbackProcedure: return "callback procedure";
                default: return "rule";
            }
        }

        private static string DescribeRequirement(ComplianceRequirement requirement)
        {
            switch (requirement)
            {
                case ComplianceRequirement.Required: return "REQ";
                case ComplianceRequirement.Recommended: return "REC";
                case ComplianceRequirement.Optional: return "OPT";
                default: return "MNI";
            }
        }

        private static string DescribeImplementation(ComplianceImplementation implementation, string? declinedError)
        {
            switch (implementation)
            {
                case ComplianceImplementation.Implemented: return "yes";
                case ComplianceImplementation.Declined: return "declined (" + (declinedError ?? "?") + ")";
                case ComplianceImplementation.Missing: return "MISSING";
                default: return "-";
            }
        }

        private static void Line(StringBuilder builder, string text)
        {
            builder.Append(text).Append('\n');
        }
    }
}
