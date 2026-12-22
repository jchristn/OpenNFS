namespace OpenNFS.Server.Internal
{
    using System;

    /// <summary>
    /// Restores the previous ambient caller when disposed. Returned by <see cref="NfsCallerContextScope.Enter"/>.
    /// </summary>
    internal sealed class NfsCallerContextScopeHandle : IDisposable
    {
        private readonly NfsCallerContext? _Previous;
        private bool _Disposed;

        internal NfsCallerContextScopeHandle(NfsCallerContext? previous)
        {
            _Previous = previous;
        }

        public void Dispose()
        {
            if (_Disposed)
            {
                return;
            }

            _Disposed = true;
            NfsCallerContextScope.Restore(_Previous);
        }
    }
}
