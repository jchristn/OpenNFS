namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs shell commands in a privileged Linux NFS client container built from
    /// <c>scripts/interop/linux/nfs-client-tls</c> (nfs-common and tlshd). Every container is named with the
    /// <see cref="ContainerPrefix"/> prefix and removed after use.
    /// </summary>
    internal static class DockerTransportClient
    {
        internal const string Image = "opennfs-test/linux-nfs-client-tls:local";
        internal const string ContainerPrefix = "onfs-tls-";

        private static readonly SemaphoreSlim BuildGate = new SemaphoreSlim(1, 1);
        private static bool _Built;

        internal static async Task<DockerCommandResult> RunAsync(string shellCommand, CancellationToken cancellationToken, IReadOnlyList<string>? extraArguments = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(shellCommand);
            await EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
            string containerName = ContainerPrefix + "client-" + Guid.NewGuid().ToString("N");
            List<string> arguments = new List<string>
            {
                "run",
                "--name",
                containerName,
                "--privileged",
                "--add-host",
                "host.docker.internal:host-gateway",
            };
            if (extraArguments is not null)
            {
                arguments.AddRange(extraArguments);
            }

            arguments.Add(Image);
            arguments.Add(shellCommand);
            try
            {
                return await DockerCli.RunAsync(arguments, cancellationToken, timeout: TimeSpan.FromMinutes(3)).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }

        private static async Task EnsureBuiltAsync(CancellationToken cancellationToken)
        {
            if (_Built)
            {
                return;
            }

            await BuildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_Built)
                {
                    return;
                }

                string context = Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "linux", "nfs-client-tls");
                await DockerCli.RunCheckedAsync(
                    new List<string> { "build", "--tag", Image, context },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(10)).ConfigureAwait(false);
                _Built = true;
            }
            finally
            {
                BuildGate.Release();
            }
        }
    }
}
