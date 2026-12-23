namespace Test.Shared.Infrastructure
{
    using System;
    using System.Globalization;

    /// <summary>
    /// Iteration count and seed for the deterministic fuzz suites. CI runs the default count; a long run sets
    /// <c>OPENNFS_FUZZ_ITERATIONS</c> (for example 100000). Every case derives its random stream from
    /// <see cref="Seed"/> and its own name, so a failure reproduces from the seed and iteration printed in the message.
    /// </summary>
    internal static class FuzzSettings
    {
        internal const string IterationsVariable = "OPENNFS_FUZZ_ITERATIONS";

        internal const string SeedVariable = "OPENNFS_FUZZ_SEED";

        internal const int DefaultIterations = 300;

        internal const int DefaultSeed = 20261222;

        internal static int Iterations
        {
            get
            {
                string? value = Environment.GetEnvironmentVariable(IterationsVariable);
                if (!string.IsNullOrWhiteSpace(value)
                    && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                    && parsed > 0)
                {
                    return parsed;
                }

                return DefaultIterations;
            }
        }

        internal static int Seed
        {
            get
            {
                string? value = Environment.GetEnvironmentVariable(SeedVariable);
                if (!string.IsNullOrWhiteSpace(value)
                    && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed;
                }

                return DefaultSeed;
            }
        }

        internal static Random CreateRandom(string target)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(target);
            int hash = 17;
            for (int index = 0; index < target.Length; index++)
            {
                hash = unchecked((hash * 31) + target[index]);
            }

            return new Random(unchecked(Seed ^ hash));
        }
    }
}
