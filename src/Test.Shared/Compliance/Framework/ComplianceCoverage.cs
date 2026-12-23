namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// Which compliance cases cover which catalog entries and errors, read from the case tags written by
    /// <see cref="ComplianceCases"/>. Also records tags that name no catalog entry, for the inventory guard.
    /// </summary>
    internal sealed class ComplianceCoverage
    {
        private const string KnownViolationPrefix = "Known violation";
        private const string KnownGapPrefix = "Known gap";
        private readonly Dictionary<string, List<string>> _ServerCases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _ClientCases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _XdrCases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _ProtocolCases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _TestedErrors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly HashSet<string> _SkippedCases = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _Problems = new List<string>();
        private readonly List<TestCaseDescriptor> _Cases = new List<TestCaseDescriptor>();

        private ComplianceCoverage()
        {
        }

        /// <summary>Gets every compliance case read, excluding the inventory suite.</summary>
        internal IReadOnlyList<TestCaseDescriptor> Cases => _Cases;

        /// <summary>Gets the problems found while reading tags: unknown entries, unknown errors, cases with no entry.</summary>
        internal IReadOnlyList<string> Problems => _Problems;

        /// <summary>
        /// Reads the coverage of the compliance suites.
        /// </summary>
        /// <param name="suites">Suites to read; suites outside the compliance prefix and the inventory suite are ignored.</param>
        /// <returns>The coverage.</returns>
        internal static ComplianceCoverage Read(IReadOnlyList<TestSuiteDescriptor> suites)
        {
            ArgumentNullException.ThrowIfNull(suites);
            ComplianceCoverage coverage = new ComplianceCoverage();
            for (int suiteIndex = 0; suiteIndex < suites.Count; suiteIndex++)
            {
                TestSuiteDescriptor suite = suites[suiteIndex];
                if (!suite.SuiteId.StartsWith(ComplianceProtocols.SuitePrefix, StringComparison.Ordinal)
                    || string.Equals(suite.SuiteId, ComplianceProtocols.InventorySuiteId, StringComparison.Ordinal))
                {
                    continue;
                }

                for (int caseIndex = 0; caseIndex < suite.Cases.Count; caseIndex++)
                {
                    coverage.Add(suite.Cases[caseIndex]);
                }
            }

            return coverage;
        }

        /// <summary>Gets the server cases (test ids) of an entry. Never null.</summary>
        /// <param name="entryId">Entry id.</param>
        /// <returns>The test ids.</returns>
        internal IReadOnlyList<string> GetServerCases(string entryId)
        {
            return Get(_ServerCases, entryId);
        }

        /// <summary>Gets the client cases (test ids) of an entry. Never null.</summary>
        /// <param name="entryId">Entry id.</param>
        /// <returns>The test ids.</returns>
        internal IReadOnlyList<string> GetClientCases(string entryId)
        {
            return Get(_ClientCases, entryId);
        }

        /// <summary>Gets the XDR round-trip cases (test ids) of an entry. Never null.</summary>
        /// <param name="entryId">Entry id.</param>
        /// <returns>The test ids.</returns>
        internal IReadOnlyList<string> GetXdrCases(string entryId)
        {
            return Get(_XdrCases, entryId);
        }

        /// <summary>Gets the conformance runs (test ids) that cover a whole protocol. Never null.</summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>The test ids.</returns>
        internal IReadOnlyList<string> GetProtocolCases(ComplianceProtocol protocol)
        {
            return Get(_ProtocolCases, ComplianceProtocols.GetPrefix(protocol));
        }

        /// <summary>
        /// Gets a value indicating whether a case is skipped on every host: its skip reason records a known violation or
        /// gap ("Known violation" or "Known gap"). A case a host cannot run (no Docker, no TLS 1.3, no Unix permission bits,
        /// no Kerberos KDC) is not reported here, because that skip depends on the host and the matrix must render the
        /// same on every host.
        /// </summary>
        /// <param name="testId">Test id.</param>
        /// <returns>True when skipped on every host.</returns>
        internal bool IsSkipped(string testId)
        {
            return _SkippedCases.Contains(testId);
        }

        /// <summary>Gets a value indicating whether some case drives the server to return an error for an entry.</summary>
        /// <param name="entryId">Entry id.</param>
        /// <param name="error">Error name.</param>
        /// <returns>True when tested.</returns>
        internal bool IsErrorTested(string entryId, string error)
        {
            return _TestedErrors.TryGetValue(entryId, out HashSet<string>? errors) && errors.Contains(error);
        }

        private static bool IsHostIndependentSkip(string? skipReason)
        {
            return skipReason is not null
                && (skipReason.StartsWith(KnownViolationPrefix, StringComparison.Ordinal)
                    || skipReason.StartsWith(KnownGapPrefix, StringComparison.Ordinal));
        }

        private static IReadOnlyList<string> Get(Dictionary<string, List<string>> map, string key)
        {
            return map.TryGetValue(key, out List<string>? values) ? values : (IReadOnlyList<string>)Array.Empty<string>();
        }

        private static void AddTo(Dictionary<string, List<string>> map, string key, string testId)
        {
            if (!map.TryGetValue(key, out List<string>? values))
            {
                values = new List<string>();
                map[key] = values;
            }

            if (!values.Contains(testId))
            {
                values.Add(testId);
            }
        }

        private void Add(TestCaseDescriptor testCase)
        {
            _Cases.Add(testCase);
            if (testCase.IsSkipped && IsHostIndependentSkip(testCase.SkipReason))
            {
                _SkippedCases.Add(testCase.TestId);
            }

            int references = 0;
            for (int index = 0; index < testCase.Tags.Count; index++)
            {
                string tag = testCase.Tags[index];
                if (TryRead(tag, ComplianceProtocols.ServerTagPrefix, out string entryId))
                {
                    references++;
                    if (CheckEntry(testCase, entryId))
                    {
                        AddTo(_ServerCases, entryId, testCase.TestId);
                    }
                }
                else if (TryRead(tag, ComplianceProtocols.ClientTagPrefix, out entryId))
                {
                    references++;
                    if (CheckEntry(testCase, entryId))
                    {
                        AddTo(_ClientCases, entryId, testCase.TestId);
                    }
                }
                else if (TryRead(tag, ComplianceProtocols.XdrTagPrefix, out entryId))
                {
                    references++;
                    if (CheckEntry(testCase, entryId))
                    {
                        AddTo(_XdrCases, entryId, testCase.TestId);
                    }
                }
                else if (TryRead(tag, ComplianceProtocols.ProtocolTagPrefix, out string prefix))
                {
                    references++;
                    if (!IsKnownPrefix(prefix))
                    {
                        _Problems.Add(testCase.TestId + ": tag '" + tag + "' names no protocol in the catalog.");
                    }
                    else
                    {
                        AddTo(_ProtocolCases, prefix, testCase.TestId);
                    }
                }
                else if (TryRead(tag, ComplianceProtocols.ErrorTagPrefix, out string qualified))
                {
                    AddError(testCase, tag, qualified);
                }
            }

            if (references == 0)
            {
                _Problems.Add(testCase.TestId + ": the compliance case references no catalog entry (no server:, client:, xdr: or protocol: tag).");
            }
        }

        private void AddError(TestCaseDescriptor testCase, string tag, string qualified)
        {
            int separator = qualified.LastIndexOf(':');
            if (separator <= 0 || separator == qualified.Length - 1)
            {
                _Problems.Add(testCase.TestId + ": tag '" + tag + "' is not err:prefix:name:ERROR.");
                return;
            }

            string entryId = qualified.Substring(0, separator);
            string error = qualified.Substring(separator + 1);
            ComplianceEntry? entry = ComplianceCatalog.Find(entryId);
            if (entry is null)
            {
                _Problems.Add(testCase.TestId + ": tag '" + tag + "' names no catalog entry.");
                return;
            }

            bool listed = string.Equals(entry.DeclinedError, error, StringComparison.Ordinal);
            for (int index = 0; index < entry.Errors.Count && !listed; index++)
            {
                listed = string.Equals(entry.Errors[index], error, StringComparison.Ordinal);
            }

            if (!listed)
            {
                _Problems.Add(testCase.TestId + ": tag '" + tag + "' names an error the catalog does not list for " + entryId + ".");
                return;
            }

            if (!_TestedErrors.TryGetValue(entryId, out HashSet<string>? errors))
            {
                errors = new HashSet<string>(StringComparer.Ordinal);
                _TestedErrors[entryId] = errors;
            }

            errors.Add(error);
        }

        private bool CheckEntry(TestCaseDescriptor testCase, string entryId)
        {
            if (ComplianceCatalog.Find(entryId) is null)
            {
                _Problems.Add(testCase.TestId + ": tag names '" + entryId + "', which is not in the catalog.");
                return false;
            }

            return true;
        }

        private static bool IsKnownPrefix(string prefix)
        {
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                if (string.Equals(ComplianceProtocols.GetPrefix(ComplianceProtocols.All[index]), prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryRead(string tag, string prefix, out string value)
        {
            if (tag.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = tag.Substring(prefix.Length);
                return true;
            }

            value = string.Empty;
            return false;
        }
    }
}
