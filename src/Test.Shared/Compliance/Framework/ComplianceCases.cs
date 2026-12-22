namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Builds compliance case descriptors whose tags link them to catalog entries, so the inventory guard
    /// (<see cref="ComplianceInventoryCases"/>) and docs/compliance-matrix.md can see which entries each case covers.
    /// Every case gets the <c>compliance</c> and <c>automated</c> tags plus one <c>server:</c>, <c>client:</c>,
    /// <c>xdr:</c> or <c>protocol:</c> tag per entry, and an <c>err:</c> tag per spec-listed error it produces.
    /// </summary>
    internal static class ComplianceCases
    {
        /// <summary>
        /// Builds a server-side case: the case drives the OpenNFS server over the wire and checks its replies.
        /// </summary>
        /// <param name="protocol">Protocol of the suite the case belongs to.</param>
        /// <param name="caseId">Case id; letters, digits, '_', '-' and '.'.</param>
        /// <param name="displayName">What the case checks, with the RFC section.</param>
        /// <param name="entryNames">Names of the entries covered, within <paramref name="protocol"/> (for example <c>OPEN</c>).</param>
        /// <param name="executeAsync">Case body.</param>
        /// <param name="errors">Spec-listed errors the case drives the server to return, as <c>NAME:ERROR</c> pairs
        /// (for example <c>OPEN:NFS4ERR_BADXDR</c>). Null means none.</param>
        /// <param name="category">Test category tag (default <see cref="TestCategories.Integration"/>).</param>
        /// <param name="skipReason">Skip reason, or null to run.</param>
        /// <returns>The descriptor.</returns>
        internal static TestCaseDescriptor Server(
            ComplianceProtocol protocol,
            string caseId,
            string displayName,
            IReadOnlyList<string> entryNames,
            Func<CancellationToken, Task> executeAsync,
            IReadOnlyList<string>? errors = null,
            string? category = null,
            string? skipReason = null)
        {
            return Build(protocol, caseId, displayName, ComplianceProtocols.ServerTagPrefix, entryNames, executeAsync, errors, category, skipReason);
        }

        /// <summary>
        /// Builds a client-side case: the case drives OpenNFS.Client against a server (in process or a Linux peer).
        /// </summary>
        /// <param name="protocol">Protocol of the suite the case belongs to.</param>
        /// <param name="caseId">Case id.</param>
        /// <param name="displayName">What the case checks.</param>
        /// <param name="entryNames">Names of the entries covered.</param>
        /// <param name="executeAsync">Case body.</param>
        /// <param name="errors">Spec-listed errors the client is shown to surface, as <c>NAME:ERROR</c>. Null means none.</param>
        /// <param name="category">Test category tag (default <see cref="TestCategories.Integration"/>).</param>
        /// <param name="skipReason">Skip reason, or null to run.</param>
        /// <returns>The descriptor.</returns>
        internal static TestCaseDescriptor Client(
            ComplianceProtocol protocol,
            string caseId,
            string displayName,
            IReadOnlyList<string> entryNames,
            Func<CancellationToken, Task> executeAsync,
            IReadOnlyList<string>? errors = null,
            string? category = null,
            string? skipReason = null)
        {
            return Build(protocol, caseId, displayName, ComplianceProtocols.ClientTagPrefix, entryNames, executeAsync, errors, category, skipReason);
        }

        /// <summary>
        /// Builds an XDR round-trip case for the argument and result types of the named entries.
        /// </summary>
        /// <param name="protocol">Protocol of the suite the case belongs to.</param>
        /// <param name="caseId">Case id.</param>
        /// <param name="displayName">What the case checks.</param>
        /// <param name="entryNames">Names of the entries whose types are round-tripped.</param>
        /// <param name="executeAsync">Case body.</param>
        /// <returns>The descriptor.</returns>
        internal static TestCaseDescriptor Xdr(
            ComplianceProtocol protocol,
            string caseId,
            string displayName,
            IReadOnlyList<string> entryNames,
            Func<CancellationToken, Task> executeAsync)
        {
            return Build(protocol, caseId, displayName, ComplianceProtocols.XdrTagPrefix, entryNames, executeAsync, null, TestCategories.Unit, null);
        }

        /// <summary>
        /// Builds an external conformance run (pynfs, Connectathon, nfstest) that covers a protocol version as a whole.
        /// </summary>
        /// <param name="protocol">Protocol of the suite the case belongs to; also the covered protocol.</param>
        /// <param name="caseId">Case id.</param>
        /// <param name="displayName">What runs and what the expected-failures list is.</param>
        /// <param name="executeAsync">Case body.</param>
        /// <param name="skipReason">Skip reason (Docker or privileged mode unavailable), or null to run.</param>
        /// <returns>The descriptor.</returns>
        internal static TestCaseDescriptor Conformance(
            ComplianceProtocol protocol,
            string caseId,
            string displayName,
            Func<CancellationToken, Task> executeAsync,
            string? skipReason)
        {
            List<string> tags = new List<string>
            {
                ComplianceProtocols.ComplianceTag,
                TestCategories.Interop,
                TestCategories.Privileged,
                TestCategories.Automated,
                ComplianceProtocols.ProtocolTagPrefix + ComplianceProtocols.GetPrefix(protocol),
            };

            return new TestCaseDescriptor(
                suiteId: ComplianceProtocols.GetSuiteId(protocol),
                caseId: caseId,
                displayName: displayName,
                executeAsync: executeAsync,
                tags: tags,
                skipReason: skipReason);
        }

        private static TestCaseDescriptor Build(
            ComplianceProtocol protocol,
            string caseId,
            string displayName,
            string rolePrefix,
            IReadOnlyList<string> entryNames,
            Func<CancellationToken, Task> executeAsync,
            IReadOnlyList<string>? errors,
            string? category,
            string? skipReason)
        {
            ArgumentNullException.ThrowIfNull(entryNames);
            ArgumentNullException.ThrowIfNull(executeAsync);
            if (entryNames.Count == 0)
            {
                throw new ArgumentException("A compliance case covers at least one catalog entry: " + caseId + ".", nameof(entryNames));
            }

            string prefix = ComplianceProtocols.GetPrefix(protocol);
            List<string> tags = new List<string>
            {
                ComplianceProtocols.ComplianceTag,
                category ?? TestCategories.Integration,
                TestCategories.Automated,
            };

            for (int index = 0; index < entryNames.Count; index++)
            {
                tags.Add(rolePrefix + QualifyName(prefix, entryNames[index]));
            }

            if (errors is not null)
            {
                for (int index = 0; index < errors.Count; index++)
                {
                    tags.Add(ComplianceProtocols.ErrorTagPrefix + QualifyName(prefix, errors[index]));
                }
            }

            return new TestCaseDescriptor(
                suiteId: ComplianceProtocols.GetSuiteId(protocol),
                caseId: caseId,
                displayName: displayName,
                executeAsync: executeAsync,
                tags: tags,
                skipReason: skipReason);
        }

        private static string QualifyName(string prefix, string name)
        {
            // A name that already carries a catalog prefix (another protocol's entry) is kept as is.
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                string candidate = ComplianceProtocols.GetPrefix(ComplianceProtocols.All[index]) + ":";
                if (name.StartsWith(candidate, StringComparison.Ordinal))
                {
                    return name;
                }
            }

            return prefix + ":" + name;
        }
    }
}
