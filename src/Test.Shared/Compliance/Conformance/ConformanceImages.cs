namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Builds, once per process, the Docker images of the conformance runs that are not shared with other suites
    /// (Connectathon and nfstest). Every tag carries the <c>onfs-comp-conf-</c> prefix. Thread safe.
    /// </summary>
    internal static class ConformanceImages
    {
        /// <summary>Connectathon (cthon04) image, built from <c>scripts/interop/connectathon</c>.</summary>
        internal const string ConnectathonImage = "onfs-comp-conf-cthon04:local";

        /// <summary>nfstest image, built from <c>scripts/interop/nfstest</c>.</summary>
        internal const string NfstestImage = "onfs-comp-conf-nfstest:local";

        private static readonly SemaphoreSlim _BuildGate = new SemaphoreSlim(1, 1);
        private static readonly HashSet<string> _BuiltImages = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Builds the Connectathon image if this process has not built it yet.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the image exists.</returns>
        internal static Task EnsureConnectathonAsync(CancellationToken cancellationToken)
        {
            return EnsureBuiltAsync(ConnectathonImage, Path.Combine("scripts", "interop", "connectathon"), cancellationToken);
        }

        /// <summary>Builds the nfstest image if this process has not built it yet.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the image exists.</returns>
        internal static Task EnsureNfstestAsync(CancellationToken cancellationToken)
        {
            return EnsureBuiltAsync(NfstestImage, Path.Combine("scripts", "interop", "nfstest"), cancellationToken);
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
                    timeout: TimeSpan.FromMinutes(20)).ConfigureAwait(false);
                _BuiltImages.Add(image);
            }
            finally
            {
                _BuildGate.Release();
            }
        }
    }
}
