namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Runs one script in a named, privileged conformance container: creates the container, copies the script in
    /// with <c>docker cp</c> (no host directory is shared with the Docker VM), starts it attached and removes it.
    /// The container reaches the Docker host as <c>host.docker.internal</c>, or joins a network when one is given.
    /// </summary>
    internal static class ConformanceContainer
    {
        /// <summary>
        /// Runs <c>sh &lt;script&gt; &lt;arguments&gt;</c> in a new container.
        /// </summary>
        /// <param name="image">Image.</param>
        /// <param name="namePrefix">Container name prefix, for example <c>onfs-comp-conf-cthon-</c>.</param>
        /// <param name="scriptRelativePath">Script path relative to the repository root.</param>
        /// <param name="arguments">Script arguments; each is quoted for the shell.</param>
        /// <param name="networkName">Docker network to join, or null to reach the Docker host.</param>
        /// <param name="timeout">Run timeout.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The attached run's exit code and output.</returns>
        internal static async Task<DockerCommandResult> RunScriptAsync(
            string image,
            string namePrefix,
            string scriptRelativePath,
            IReadOnlyList<string> arguments,
            string? networkName,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(image);
            ArgumentException.ThrowIfNullOrWhiteSpace(namePrefix);
            ArgumentException.ThrowIfNullOrWhiteSpace(scriptRelativePath);
            ArgumentNullException.ThrowIfNull(arguments);

            string containerName = namePrefix + Guid.NewGuid().ToString("N");
            string scriptPath = Path.Combine(RepositoryPaths.GetRepositoryRoot(), scriptRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string containerScript = "/tmp/" + Path.GetFileName(scriptPath);
            List<string> words = new List<string> { "sh", containerScript };
            for (int index = 0; index < arguments.Count; index++)
            {
                words.Add(QuoteShell(arguments[index]));
            }

            List<string> create = new List<string> { "create", "--name", containerName, "--privileged" };
            if (string.IsNullOrWhiteSpace(networkName))
            {
                create.Add("--add-host");
                create.Add("host.docker.internal:host-gateway");
            }
            else
            {
                create.Add("--network");
                create.Add(networkName);
            }

            create.Add(image);
            create.Add(string.Join(" ", words));
            try
            {
                await DockerCli.RunCheckedAsync(create, cancellationToken, timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                await DockerCli.RunCheckedAsync(
                    new List<string> { "cp", scriptPath, containerName + ":" + containerScript },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                return await DockerCli.RunAsync(
                    new List<string> { "start", "--attach", containerName },
                    cancellationToken,
                    timeout: timeout).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }

        /// <summary>Formats a port for a script argument.</summary>
        /// <param name="port">Port.</param>
        /// <returns>The invariant string.</returns>
        internal static string FormatPort(int port)
        {
            return port.ToString(CultureInfo.InvariantCulture);
        }

        private static string QuoteShell(string value)
        {
            return "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        }
    }
}
