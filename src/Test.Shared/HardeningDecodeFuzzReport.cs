namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using OpenNFS.Rpc.Generated;

    /// <summary>
    /// Counts what one fuzz target sent and received. When <c>OPENNFS_FUZZ_VERBOSE</c> is set, the summary is written to the
    /// console so a long run (<c>OPENNFS_FUZZ_ITERATIONS=100000</c>) can report its counts and wall time.
    /// </summary>
    internal sealed class HardeningDecodeFuzzReport
    {
        internal const string VerboseVariable = "OPENNFS_FUZZ_VERBOSE";

        private readonly Dictionary<string, int> _Outcomes = new Dictionary<string, int>(StringComparer.Ordinal);

        internal HardeningDecodeFuzzReport(string target)
        {
            Target = target;
        }

        internal string Target { get; }

        internal int ValidInputs { get; private set; }

        internal int InvalidInputs { get; private set; }

        internal int Iterations { get; private set; }

        internal TimeSpan Elapsed { get; private set; }

        internal void Record(bool valid, accept_stat? status)
        {
            Record(valid, status?.ToString() ?? "MSG_DENIED");
        }

        internal void Record(bool valid, string outcome)
        {
            if (valid)
            {
                ValidInputs++;
            }
            else
            {
                InvalidInputs++;
            }

            string key = (valid ? "valid:" : "invalid:") + outcome;
            _Outcomes.TryGetValue(key, out int count);
            _Outcomes[key] = count + 1;
        }

        internal void Finish(int iterations, TimeSpan elapsed)
        {
            Iterations = iterations;
            Elapsed = elapsed;
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(VerboseVariable)))
            {
                Console.WriteLine(ToString());
            }
        }

        public override string ToString()
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("[fuzz] ").Append(Target)
                .Append(" iterations=").Append(Iterations.ToString(CultureInfo.InvariantCulture))
                .Append(" valid=").Append(ValidInputs.ToString(CultureInfo.InvariantCulture))
                .Append(" invalid=").Append(InvalidInputs.ToString(CultureInfo.InvariantCulture))
                .Append(" wall=").Append(Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append('s');
            foreach (KeyValuePair<string, int> outcome in _Outcomes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                builder.Append(' ').Append(outcome.Key).Append('=').Append(outcome.Value.ToString(CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }
    }
}
