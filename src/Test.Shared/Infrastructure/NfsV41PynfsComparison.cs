namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// Compares a pynfs <c>--jsonout</c> results document against a checked-in expected-failures list.
    /// The list holds one test code per line; text after <c>#</c> is the reason and blank lines are ignored.
    /// Failures not on the list are unexpected; listed codes that passed are reported as fixed.
    /// </summary>
    internal sealed class NfsV41PynfsComparison
    {
        private NfsV41PynfsComparison(
            int total,
            int passed,
            int failed,
            int notRun,
            IReadOnlyList<string> unexpectedFailures,
            IReadOnlyList<string> expectedFailures,
            IReadOnlyList<string> unexpectedPasses,
            IReadOnlyDictionary<string, string> failureMessages)
        {
            Total = total;
            Passed = passed;
            Failed = failed;
            NotRun = notRun;
            UnexpectedFailures = unexpectedFailures;
            ExpectedFailures = expectedFailures;
            UnexpectedPasses = unexpectedPasses;
            FailureMessages = failureMessages;
        }

        internal int Total { get; }

        internal int Passed { get; }

        internal int Failed { get; }

        /// <summary>Gets the number of tests pynfs did not run (not selected, or omitted by dependency).</summary>
        internal int NotRun { get; }

        internal IReadOnlyList<string> UnexpectedFailures { get; }

        internal IReadOnlyList<string> ExpectedFailures { get; }

        internal IReadOnlyList<string> UnexpectedPasses { get; }

        internal IReadOnlyDictionary<string, string> FailureMessages { get; }

        internal bool IsSuccess => UnexpectedFailures.Count == 0;

        internal static Dictionary<string, string> ReadExpectedFailures(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            Dictionary<string, string> expected = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine;
                string reason = string.Empty;
                int hashIndex = line.IndexOf('#');
                if (hashIndex >= 0)
                {
                    reason = line.Substring(hashIndex + 1).Trim();
                    line = line.Substring(0, hashIndex);
                }

                line = line.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                expected[line] = reason;
            }

            return expected;
        }

        internal static NfsV41PynfsComparison Compare(string resultsJson, IReadOnlyDictionary<string, string> expectedFailures)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(resultsJson);
            ArgumentNullException.ThrowIfNull(expectedFailures);

            using JsonDocument document = JsonDocument.Parse(resultsJson);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("testcase", out JsonElement cases) || cases.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("The pynfs results document has no 'testcase' array.");
            }

            int total = 0;
            int passed = 0;
            int failed = 0;
            int notRun = 0;
            List<string> unexpectedFailures = new List<string>();
            List<string> expected = new List<string>();
            List<string> unexpectedPasses = new List<string>();
            Dictionary<string, string> messages = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (JsonElement testCase in cases.EnumerateArray())
            {
                total++;
                string code = testCase.TryGetProperty("code", out JsonElement codeElement) ? codeElement.GetString() ?? string.Empty : string.Empty;
                if (testCase.TryGetProperty("failure", out JsonElement failure))
                {
                    failed++;
                    string message = failure.TryGetProperty("message", out JsonElement messageElement) ? messageElement.ToString() : string.Empty;
                    messages[code] = message;
                    if (expectedFailures.ContainsKey(code))
                    {
                        expected.Add(code);
                    }
                    else
                    {
                        unexpectedFailures.Add(code);
                    }
                }
                else if (testCase.TryGetProperty("skipped", out _))
                {
                    notRun++;
                }
                else
                {
                    passed++;
                    if (expectedFailures.ContainsKey(code))
                    {
                        unexpectedPasses.Add(code);
                    }
                }
            }

            unexpectedFailures.Sort(StringComparer.Ordinal);
            expected.Sort(StringComparer.Ordinal);
            unexpectedPasses.Sort(StringComparer.Ordinal);
            return new NfsV41PynfsComparison(total, passed, failed, notRun, unexpectedFailures, expected, unexpectedPasses, messages);
        }

        internal string Describe()
        {
            return Describe("pynfs NFSv4.1");
        }

        internal string Describe(string label)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append(CultureInfo.InvariantCulture, $"{label}: {Total} tests, {Passed} passed, {Failed} failed ({ExpectedFailures.Count} expected), {NotRun} not run.");
            AppendList(builder, "Unexpected failures", UnexpectedFailures, includeMessages: true);
            AppendList(builder, "Expected failures", ExpectedFailures, includeMessages: false);
            AppendList(builder, "Listed as expected failures but passed (remove from the list)", UnexpectedPasses, includeMessages: false);
            return builder.ToString();
        }

        private void AppendList(StringBuilder builder, string title, IReadOnlyList<string> codes, bool includeMessages)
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
                if (includeMessages && FailureMessages.TryGetValue(codes[index], out string? message) && !string.IsNullOrWhiteSpace(message))
                {
                    builder.Append(": ").Append(message.Replace(Environment.NewLine, " ", StringComparison.Ordinal));
                }
            }
        }
    }
}
