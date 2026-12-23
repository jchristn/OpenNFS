namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs <see cref="Nfs40CompoundExecutor.SweepExpiredStateAsync"/> periodically, every quarter lease (at least once a
    /// second), so an NFSv4.0 client that stops sending requests loses its state one lease later even on an idle server
    /// (RFC 7530 Section 9.6.3).
    /// </summary>
    /// <remarks>
    /// The timer holds the executor through a weak reference and stops itself once the executor is collected, so it never
    /// keeps a stopped listener's state alive. Ticks never overlap.
    /// </remarks>
    internal sealed class Nfs40LeaseSweeper
    {
        private static readonly TimeSpan _MinimumInterval = TimeSpan.FromSeconds(1);

        private readonly WeakReference<Nfs40CompoundExecutor> _Executor;
        private Timer? _Timer;
        private int _Running;

        private Nfs40LeaseSweeper(Nfs40CompoundExecutor executor)
        {
            _Executor = new WeakReference<Nfs40CompoundExecutor>(executor);
        }

        internal static void Start(Nfs40CompoundExecutor executor)
        {
            ArgumentNullException.ThrowIfNull(executor);
            TimeSpan quarter = TimeSpan.FromTicks(executor.StateManager.LeaseWindow.Ticks / 4L);
            TimeSpan interval = quarter > _MinimumInterval ? quarter : _MinimumInterval;
            Nfs40LeaseSweeper sweeper = new Nfs40LeaseSweeper(executor);
            sweeper._Timer = new Timer(static state => ((Nfs40LeaseSweeper)state!).OnTick(), sweeper, interval, interval);
        }

        private void OnTick()
        {
            if (!_Executor.TryGetTarget(out Nfs40CompoundExecutor? executor))
            {
                _Timer?.Dispose();
                return;
            }

            if (Interlocked.Exchange(ref _Running, 1) == 1)
            {
                return;
            }

            _ = RunAsync(executor);
        }

        private async Task RunAsync(Nfs40CompoundExecutor executor)
        {
            try
            {
                // Not cancelled: the cleanups are drained before they are released, so a cancelled sweep would drop them.
                await executor.SweepExpiredStateAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A host failure while releasing an expired client's locks must not stop lease expiry; the next tick
                // retries.
            }
            finally
            {
                Interlocked.Exchange(ref _Running, 0);
            }
        }
    }
}
