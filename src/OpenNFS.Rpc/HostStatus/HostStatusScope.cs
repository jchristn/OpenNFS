namespace OpenNFS.Rpc.HostStatus
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Carries the status a host callback chose (<see cref="IHostStatusException"/>) past the many places where a protocol
    /// handler maps, wraps, or swallows a host's exceptions, to the one place that answers the operation.
    /// </summary>
    /// <remarks>
    /// A handler enters a scope for each NFSv3 procedure or NFSv4 operation. The instrumentation every host callback passes
    /// through notes the exception (<see cref="WatchAsync{T}(Task{T})"/>). When the operation then fails, the noted status
    /// replaces the mapped one (<see cref="Resolve"/>); an operation that succeeds anyway stays successful.
    /// </remarks>
    internal sealed class HostStatusScope : IDisposable
    {
        private static readonly AsyncLocal<HostStatusScope?> _Current = new AsyncLocal<HostStatusScope?>();

        private readonly HostStatusScope? _Previous;
        private int _Kind;

        private HostStatusScope(HostStatusScope? previous)
        {
            _Previous = previous;
        }

        /// <summary>
        /// Gets the status noted in this scope.
        /// </summary>
        internal HostStatusKind Kind => (HostStatusKind)Volatile.Read(ref _Kind);

        /// <summary>
        /// Begins a scope for the current asynchronous flow. Dispose it in the method that began it.
        /// </summary>
        /// <returns>The scope.</returns>
        internal static HostStatusScope Enter()
        {
            HostStatusScope scope = new HostStatusScope(_Current.Value);
            _Current.Value = scope;
            return scope;
        }

        /// <summary>
        /// Notes the status of an exception in the current scope, if it chooses one. Returns false, so it can be an exception
        /// filter that catches nothing.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>False.</returns>
        internal static bool Note(Exception exception)
        {
            if (exception is IHostStatusException chosen)
            {
                HostStatusScope? scope = _Current.Value;
                if (scope is not null)
                {
                    Volatile.Write(ref scope._Kind, (int)chosen.HostStatus);
                }
            }

            return false;
        }

        /// <summary>
        /// Waits for a host callback and notes the status it chose.
        /// </summary>
        /// <typeparam name="T">The result type.</typeparam>
        /// <param name="call">The callback's task.</param>
        /// <returns>The same outcome.</returns>
        internal static Task<T> WatchAsync<T>(Task<T> call)
        {
            return call is null || call.IsCompletedSuccessfully ? call! : WatchSlowAsync(call);
        }

        /// <summary>
        /// Waits for a host callback without a result and notes the status it chose.
        /// </summary>
        /// <param name="call">The callback's task.</param>
        /// <returns>The same outcome.</returns>
        internal static Task WatchAsync(Task call)
        {
            return call is null || call.IsCompletedSuccessfully ? call! : WatchSlowAsync(call);
        }

        /// <summary>
        /// Waits for a host callback and notes the status it chose.
        /// </summary>
        /// <typeparam name="T">The result type.</typeparam>
        /// <param name="call">The callback's task.</param>
        /// <returns>The same outcome.</returns>
        internal static ValueTask<T> WatchAsync<T>(ValueTask<T> call)
        {
            return call.IsCompletedSuccessfully ? call : new ValueTask<T>(WatchSlowAsync(call.AsTask()));
        }

        /// <summary>
        /// Chooses the status to answer a failed operation with.
        /// </summary>
        /// <typeparam name="TStatus">The protocol's status type.</typeparam>
        /// <param name="mapped">The status the handler mapped.</param>
        /// <param name="success">The protocol's success status.</param>
        /// <param name="tryAgainLater">The status for <see cref="HostStatusKind.TryAgainLater"/>.</param>
        /// <param name="notPermitted">The status for <see cref="HostStatusKind.NotPermitted"/>.</param>
        /// <param name="replaceableByNotPermitted">
        /// The statuses a refused permission is mapped to. Another status has a cause of its own, such as a name that exists,
        /// and stays.
        /// </param>
        /// <returns>The status to answer.</returns>
        internal TStatus Resolve<TStatus>(TStatus mapped, TStatus success, TStatus tryAgainLater, TStatus notPermitted, ReadOnlySpan<TStatus> replaceableByNotPermitted)
            where TStatus : struct, Enum
        {
            HostStatusKind kind = Kind;
            if (kind == HostStatusKind.None || mapped.Equals(success))
            {
                return mapped;
            }

            if (kind == HostStatusKind.TryAgainLater)
            {
                return tryAgainLater;
            }

            for (int index = 0; index < replaceableByNotPermitted.Length; index++)
            {
                if (mapped.Equals(replaceableByNotPermitted[index]))
                {
                    return notPermitted;
                }
            }

            return mapped;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _Current.Value = _Previous;
        }

        private static async Task<T> WatchSlowAsync<T>(Task<T> call)
        {
            try
            {
                return await call.ConfigureAwait(false);
            }
            catch (Exception exception) when (Note(exception))
            {
                throw;
            }
        }

        private static async Task WatchSlowAsync(Task call)
        {
            try
            {
                await call.ConfigureAwait(false);
            }
            catch (Exception exception) when (Note(exception))
            {
                throw;
            }
        }
    }
}
