namespace Test.Shared.Compliance
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A cross-process lock, held as a directory, that serializes runs of privileged Linux knfsd containers: knfsd is
    /// one kernel service per Docker VM, so two containers at once fight over nfsd. The directory is
    /// <c>OPENNFS_KNFSD_LOCK_DIR</c> when set, else <c>opennfs-knfsd.lock</c> in the temporary directory. Dispose
    /// releases it.
    /// </summary>
    internal sealed class NfsV41KnfsdLock : IDisposable
    {
        private readonly string _Path;
        private bool _Released;

        private NfsV41KnfsdLock(string path)
        {
            _Path = path;
        }

        /// <summary>Waits until the lock is free and takes it.</summary>
        /// <param name="timeout">How long to wait.</param>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The held lock.</returns>
        internal static async Task<NfsV41KnfsdLock> AcquireAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            string? configured = Environment.GetEnvironmentVariable("OPENNFS_KNFSD_LOCK_DIR");
            string path = string.IsNullOrWhiteSpace(configured) ? Path.Combine(Path.GetTempPath(), "opennfs-knfsd.lock") : configured;
            DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await TryMakeDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
                {
                    return new NfsV41KnfsdLock(path);
                }

                if (DateTimeOffset.UtcNow > deadline)
                {
                    throw new TimeoutException("The knfsd lock '" + path + "' was not released within " + timeout + ".");
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<bool> TryMakeDirectoryAsync(string path, CancellationToken cancellationToken)
        {
            // mkdir(2) fails when the directory exists, which makes it the atomic test-and-set shell scripts use for
            // the same lock; Directory.CreateDirectory would succeed on an existing directory.
            ProcessStartInfo start = new ProcessStartInfo("mkdir")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(path);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start mkdir.");
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_Released)
            {
                return;
            }

            _Released = true;
            try
            {
                Directory.Delete(_Path, recursive: true);
            }
            catch (IOException)
            {
                // Already gone.
            }
        }
    }
}
