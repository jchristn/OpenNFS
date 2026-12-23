namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A reader-writer gate for cases that measure <see cref="GC.GetTotalAllocatedBytes(bool)"/>, which counts every
    /// allocation in the process. The runner executes the cases of one suite in parallel, so a suite whose cases measure
    /// allocations runs every other case through <see cref="RunSharedAsync"/> (any number at once) and each measuring case
    /// through <see cref="RunExclusiveAsync"/> (alone, after the shared cases in flight have finished). New shared cases
    /// wait while an exclusive case is queued. Thread safe.
    /// </summary>
    internal static class AllocationMeasurementGate
    {
        private static readonly SemaphoreSlim _Entry = new SemaphoreSlim(1, 1);
        private static readonly SemaphoreSlim _NoSharedHolders = new SemaphoreSlim(1, 1);
        private static int _SharedHolders;

        /// <summary>Runs <paramref name="execute"/> alongside other shared cases but never alongside an exclusive one.</summary>
        internal static async Task RunSharedAsync(Func<CancellationToken, Task> execute, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(execute);
            await _Entry.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (Interlocked.Increment(ref _SharedHolders) == 1)
                {
                    try
                    {
                        await _NoSharedHolders.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        Interlocked.Decrement(ref _SharedHolders);
                        throw;
                    }
                }
            }
            finally
            {
                _Entry.Release();
            }

            try
            {
                await execute(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (Interlocked.Decrement(ref _SharedHolders) == 0)
                {
                    _NoSharedHolders.Release();
                }
            }
        }

        /// <summary>Runs <paramref name="execute"/> with no other gated case running.</summary>
        internal static async Task RunExclusiveAsync(Func<CancellationToken, Task> execute, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(execute);
            await _Entry.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _NoSharedHolders.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await execute(cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _NoSharedHolders.Release();
                }
            }
            finally
            {
                _Entry.Release();
            }
        }
    }
}
