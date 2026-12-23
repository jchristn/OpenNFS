namespace OpenNFS.Client.Internal.TransportPipeline
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    internal static class OpenNfsTransportPipelineTimeout
    {
        internal static Task<T> ExecuteAsync<T>(
            Func<CancellationToken, Task<T>> action,
            TimeSpan timeout,
            string operationName,
            CancellationToken cancellationToken)
        {
            return ExecuteAsync(action, timeout, operationName, null, cancellationToken);
        }

        internal static async Task<T> ExecuteAsync<T>(
            Func<CancellationToken, Task<T>> action,
            TimeSpan timeout,
            string operationName,
            Action? onTimeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentNullException.ThrowIfNull(operationName);

            using CancellationTokenSource timeoutCancellationTokenSource = new CancellationTokenSource();
            using CancellationTokenSource linkedCancellationTokenSource =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCancellationTokenSource.Token);

            // The delay gets its own token so a call that completes first also stops the timer: otherwise every call left a
            // timer queued for the full response timeout (30 s by default) after it returned.
            using CancellationTokenSource delayCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            Task<T> operationTask = action(linkedCancellationTokenSource.Token);
            Task timeoutTask = Task.Delay(timeout, delayCancellationTokenSource.Token);
            Task completedTask = await Task.WhenAny(operationTask, timeoutTask).ConfigureAwait(false);

            if (completedTask == operationTask)
            {
                delayCancellationTokenSource.Cancel();
                timeoutCancellationTokenSource.Cancel();
                return await operationTask.ConfigureAwait(false);
            }

            // The operation is abandoned (timeout or caller cancellation): it is cancelled below and may still end faulted, for
            // example when a write fails as the connection closes. Observe that outcome so it never surfaces as an
            // UnobservedTaskException.
            ObserveAbandoned(operationTask);
            if (!cancellationToken.IsCancellationRequested)
            {
                // Before the operation's token is cancelled, so the operation can tell this timeout from caller cancellation.
                onTimeout?.Invoke();
            }

            timeoutCancellationTokenSource.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("The client operation '" + operationName + "' exceeded the configured timeout of " + timeout + ".");
        }

        private static void ObserveAbandoned(Task operationTask)
        {
            _ = operationTask.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
