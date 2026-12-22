namespace OpenNFS.Server.Internal
{
    using System;
    using System.Threading;

    /// <summary>
    /// Carries the <see cref="NfsCallerContext"/> of the protocol call being served across the asynchronous call chain,
    /// so the host-facing decorators can attach it to every request they forward without each protocol handler threading
    /// it through by hand. A protocol dispatcher enters a scope once per RPC call; code that runs on behalf of no caller
    /// (lease cleanup) enters a suppressed scope.
    /// </summary>
    internal static class NfsCallerContextScope
    {
        private static readonly AsyncLocal<NfsCallerContext?> CurrentContext = new AsyncLocal<NfsCallerContext?>();

        internal static NfsCallerContext? Current
        {
            get
            {
                return CurrentContext.Value;
            }
        }

        internal static NfsCallerContextScopeHandle Enter(NfsCallerContext? caller)
        {
            NfsCallerContext? previous = CurrentContext.Value;
            CurrentContext.Value = caller;
            return new NfsCallerContextScopeHandle(previous);
        }

        internal static NfsCallerContextScopeHandle Suppress()
        {
            return Enter(null);
        }

        internal static T Attach<T>(T request)
            where T : class, INfsCallerBearingRequest
        {
            NfsCallerContext? caller = CurrentContext.Value;
            if (caller is not null && request is not null)
            {
                request.AttachCaller(caller);
            }

            return request!;
        }

        /// <summary>
        /// Replaces the ambient caller for the rest of the calling async method. The runtime restores the previous
        /// value when that async method completes, so no handle is returned.
        /// </summary>
        /// <param name="caller">The caller context to make current.</param>
        internal static void Replace(NfsCallerContext? caller)
        {
            CurrentContext.Value = caller;
        }

        internal static void Restore(NfsCallerContext? previous)
        {
            CurrentContext.Value = previous;
        }
    }
}
