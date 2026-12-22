namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Compares a conformance run with its checked-in expected-failures list. The run passes only when the failures
    /// are exactly the listed tests: a failure not on the list fails the run, and so does a listed test that passed
    /// (its entry must be removed). Listed tests that did not run are reported but do not fail the run.
    /// </summary>
    internal sealed class ConformanceComparison
    {
        private ConformanceComparison(
            string label,
            int ran,
            int passed,
            IReadOnlyList<string> unexpectedFailures,
            IReadOnlyList<string> expectedFailures,
            IReadOnlyList<string> unexpectedPasses,
            IReadOnlyList<string> listedNotRun,
            IReadOnlyDictionary<string, string> details)
        {
            Label = label;
            Ran = ran;
            Passed = passed;
            UnexpectedFailures = unexpectedFailures;
            ExpectedFailures = expectedFailures;
            UnexpectedPasses = unexpectedPasses;
            ListedNotRun = listedNotRun;
            Details = details;
        }

        /// <summary>Gets the run label.</summary>
        internal string Label { get; }

        /// <summary>Gets the number of tests that ran.</summary>
        internal int Ran { get; }

        /// <summary>Gets the number of tests that passed.</summary>
        internal int Passed { get; }

        /// <summary>Gets failures not on the list.</summary>
        internal IReadOnlyList<string> UnexpectedFailures { get; }

        /// <summary>Gets failures on the list.</summary>
        internal IReadOnlyList<string> ExpectedFailures { get; }

        /// <summary>Gets listed tests that passed.</summary>
        internal IReadOnlyList<string> UnexpectedPasses { get; }

        /// <summary>Gets listed tests that did not run.</summary>
        internal IReadOnlyList<string> ListedNotRun { get; }

        /// <summary>Gets the failure text per failed test.</summary>
        internal IReadOnlyDictionary<string, string> Details { get; }

        /// <summary>Gets a value indicating whether the failures exactly match the list.</summary>
        internal bool IsSuccess => UnexpectedFailures.Count == 0 && UnexpectedPasses.Count == 0;

        /// <summary>
        /// Compares an outcome with the expected failures.
        /// </summary>
        /// <param name="label">Run label for messages.</param>
        /// <param name="outcome">Run outcome.</param>
        /// <param name="expectedFailures">Expected failures (code to reason).</param>
        /// <returns>The comparison.</returns>
        internal static ConformanceComparison Compare(string label, ConformanceOutcome outcome, IReadOnlyDictionary<string, string> expectedFailures)
        {
            ArgumentNullException.ThrowIfNull(outcome);
            ArgumentNullException.ThrowIfNull(expectedFailures);
            List<string> unexpectedFailures = new List<string>();
            List<string> expected = new List<string>();
            List<string> unexpectedPasses = new List<string>();
            List<string> notRun = new List<string>();
            int passed = 0;
            foreach (KeyValuePair<string, bool> result in outcome.Results)
            {
                bool listed = expectedFailures.ContainsKey(result.Key);
                if (result.Value)
                {
                    passed++;
                    if (listed)
                    {
                        unexpectedPasses.Add(result.Key);
                    }
                }
                else if (listed)
                {
                    expected.Add(result.Key);
                }
                else
                {
                    unexpectedFailures.Add(result.Key);
                }
            }

            foreach (string code in expectedFailures.Keys)
            {
                if (!outcome.Results.ContainsKey(code))
                {
                    notRun.Add(code);
                }
            }

            unexpectedFailures.Sort(StringComparer.Ordinal);
            expected.Sort(StringComparer.Ordinal);
            unexpectedPasses.Sort(StringComparer.Ordinal);
            notRun.Sort(StringComparer.Ordinal);
            return new ConformanceComparison(label, outcome.Results.Count, passed, unexpectedFailures, expected, unexpectedPasses, notRun, outcome.Details);
        }

        /// <summary>
        /// Describes the comparison.
        /// </summary>
        /// <returns>The description.</returns>
        internal string Describe()
        {
            StringBuilder builder = new StringBuilder();
            builder.Append(CultureInfo.InvariantCulture, $"{Label}: {Ran} tests ran, {Passed} passed, {Ran - Passed} failed ({ExpectedFailures.Count} expected).");
            AppendList(builder, "Unexpected failures", UnexpectedFailures, includeDetails: true);
            AppendList(builder, "Expected failures", ExpectedFailures, includeDetails: false);
            AppendList(builder, "Listed as expected failures but passed (remove from the list)", UnexpectedPasses, includeDetails: false);
            AppendList(builder, "Listed as expected failures but did not run", ListedNotRun, includeDetails: false);
            return builder.ToString();
        }

        private void AppendList(StringBuilder builder, string title, IReadOnlyList<string> codes, bool includeDetails)
        {
            if (codes.Count == 0)
            {
                return;
            }

            builder.AppendLine();
            builder.Append(title).Append(':');
            for (int index = 0; index < codes.Count; index++)
            {
                builder.AppendLine();
                builder.Append("  ").Append(codes[index]);
                if (includeDetails && Details.TryGetValue(codes[index], out string? detail) && !string.IsNullOrWhiteSpace(detail))
                {
                    builder.Append(": ").Append(detail.Replace(Environment.NewLine, " ", StringComparison.Ordinal));
                }
            }
        }
    }
}
