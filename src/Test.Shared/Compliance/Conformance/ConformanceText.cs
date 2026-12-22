namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Text helpers for conformance run messages.
    /// </summary>
    internal static class ConformanceText
    {
        /// <summary>
        /// Gets the last 12000 characters of a run's output.
        /// </summary>
        /// <param name="text">Text, or null.</param>
        /// <returns>The tail, never null.</returns>
        internal static string Tail(string? text)
        {
            const int Limit = 12000;
            if (string.IsNullOrEmpty(text) || text.Length <= Limit)
            {
                return text ?? string.Empty;
            }

            return "..." + text.Substring(text.Length - Limit);
        }

        /// <summary>
        /// Saves a run's full output under <c>onfs-comp-conf-logs</c> in the temporary directory.
        /// </summary>
        /// <param name="label">Run label; turned into the file name.</param>
        /// <param name="text">Output.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The file path.</returns>
        internal static async Task<string> SaveLogAsync(string label, string text, CancellationToken cancellationToken)
        {
            StringBuilder name = new StringBuilder();
            for (int index = 0; index < label.Length; index++)
            {
                name.Append(char.IsAsciiLetterOrDigit(label[index]) ? label[index] : '-');
            }

            string directory = Path.Combine(Path.GetTempPath(), "onfs-comp-conf-logs");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, name.ToString() + ".log");
            await File.WriteAllTextAsync(path, text ?? string.Empty, cancellationToken).ConfigureAwait(false);
            return path;
        }
    }
}
