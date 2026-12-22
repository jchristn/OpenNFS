namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// The outcome of one pynfs container run: the container's exit code and output, and the JSON results
    /// document pynfs wrote (empty when it wrote none).
    /// </summary>
    internal sealed class NfsV41PynfsRunResult
    {
        internal NfsV41PynfsRunResult(DockerCommandResult container, string resultsJson)
        {
            Container = container;
            ResultsJson = resultsJson ?? string.Empty;
        }

        internal DockerCommandResult Container { get; }

        internal string ResultsJson { get; }
    }
}
