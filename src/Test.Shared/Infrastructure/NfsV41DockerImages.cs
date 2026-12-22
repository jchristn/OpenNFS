namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Builds, once per process, the Docker images the NFSv4.1 interop cases use. Every tag carries the
    /// <c>onfs-v41-</c> prefix so these images never collide with images owned by other suites.
    /// </summary>
    internal static class NfsV41DockerImages
    {
        internal const string LinuxClientImage = "onfs-v41-linux-client:local";
        internal const string PynfsImage = "onfs-v41-pynfs:local";
        internal const string KnfsdImage = "onfs-v41-knfsd:local";

        private static readonly SemaphoreSlim _BuildGate = new SemaphoreSlim(1, 1);
        private static readonly HashSet<string> _BuiltImages = new HashSet<string>(StringComparer.Ordinal);

        internal static Task EnsureLinuxClientAsync(CancellationToken cancellationToken)
        {
            return EnsureBuiltAsync(LinuxClientImage, Path.Combine("scripts", "interop", "linux", "nfs-client"), cancellationToken);
        }

        internal static Task EnsurePynfsAsync(CancellationToken cancellationToken)
        {
            return EnsureBuiltAsync(PynfsImage, Path.Combine("scripts", "interop", "pynfs"), cancellationToken);
        }

        internal static Task EnsureKnfsdAsync(CancellationToken cancellationToken)
        {
            return EnsureBuiltAsync(KnfsdImage, Path.Combine("scripts", "interop", "linux", "nfs-server-knfsd"), cancellationToken);
        }

        private static async Task EnsureBuiltAsync(string image, string relativeContextDirectory, CancellationToken cancellationToken)
        {
            await _BuildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_BuiltImages.Contains(image))
                {
                    return;
                }

                string contextDirectory = Path.Combine(RepositoryPaths.GetRepositoryRoot(), relativeContextDirectory);
                await DockerCli.RunCheckedAsync(
                    new List<string> { "build", "--tag", image, contextDirectory },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(15)).ConfigureAwait(false);
                _BuiltImages.Add(image);
            }
            finally
            {
                _BuildGate.Release();
            }
        }
    }
}
