namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Per-test outcomes of one external conformance run (test code to passed), read from result lines of the form
    /// <c>PREFIX code PASS</c> or <c>PREFIX code FAIL ...</c>. Later lines for the same code win.
    /// </summary>
    internal sealed class ConformanceOutcome
    {
        private ConformanceOutcome(IReadOnlyDictionary<string, bool> results, IReadOnlyDictionary<string, string> details)
        {
            Results = results;
            Details = details;
        }

        /// <summary>Gets the outcome of each test that ran: true when it passed.</summary>
        internal IReadOnlyDictionary<string, bool> Results { get; }

        /// <summary>Gets the text after FAIL for failed tests.</summary>
        internal IReadOnlyDictionary<string, string> Details { get; }

        /// <summary>
        /// Parses result lines.
        /// </summary>
        /// <param name="output">Run output.</param>
        /// <param name="prefix">Line prefix, for example <c>CTHON</c>.</param>
        /// <returns>The outcome.</returns>
        internal static ConformanceOutcome Parse(string output, string prefix)
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
            Dictionary<string, bool> results = new Dictionary<string, bool>(StringComparer.Ordinal);
            Dictionary<string, string> details = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] lines = output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string[] words = lines[index].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 3 || !string.Equals(words[0], prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(words[2], "PASS", StringComparison.Ordinal) || string.Equals(words[2], "OK", StringComparison.Ordinal))
                {
                    results[words[1]] = true;
                    details.Remove(words[1]);
                }
                else if (string.Equals(words[2], "FAIL", StringComparison.Ordinal))
                {
                    results[words[1]] = false;
                    details[words[1]] = string.Join(" ", words, 3, words.Length - 3);
                }
            }

            return new ConformanceOutcome(results, details);
        }

        /// <summary>
        /// Builds an outcome from known results.
        /// </summary>
        /// <param name="results">Test code to passed.</param>
        /// <param name="details">Failure text per failed code.</param>
        /// <returns>The outcome.</returns>
        internal static ConformanceOutcome FromResults(IReadOnlyDictionary<string, bool> results, IReadOnlyDictionary<string, string> details)
        {
            ArgumentNullException.ThrowIfNull(results);
            ArgumentNullException.ThrowIfNull(details);
            return new ConformanceOutcome(results, details);
        }
    }
}
