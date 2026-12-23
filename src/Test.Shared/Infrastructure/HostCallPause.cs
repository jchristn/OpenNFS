namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A one-shot pause point inside a host call: the first matching call signals <see cref="Reached"/> and then waits
    /// until <see cref="Resume"/> is called. Thread safe.
    /// </summary>
    internal sealed class HostCallPause
    {
        private readonly TaskCompletionSource<bool> _Reached = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _Resumed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _Triggered;

        internal HostCallPause(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            SourcePath = sourcePath;
        }

        /// <summary>Gets the source path whose host call pauses.</summary>
        internal string SourcePath { get; }

        /// <summary>Gets a task that completes when a host call reached the pause.</summary>
        internal Task Reached => _Reached.Task;

        /// <summary>Lets the paused call continue (and any later call pass without pausing).</summary>
        internal void Resume()
        {
            _Resumed.TrySetResult(true);
        }

        /// <summary>Pauses the calling host call when it is the first one to arrive.</summary>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <returns>A task that completes when the call may continue.</returns>
        internal async Task WaitIfFirstAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _Triggered, 1) != 0)
            {
                return;
            }

            _Reached.TrySetResult(true);
            await _Resumed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
