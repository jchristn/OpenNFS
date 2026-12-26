namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The protocol services of a server that hold revocable state. Services are held weakly, as they are by the delegation registry:
    /// a server object may outlive the listeners started on it.
    /// </summary>
    internal sealed class NfsRevocableStateRegistry
    {
        private readonly object _SyncRoot = new object();
        private readonly List<WeakReference<INfsRevocableState>> _Services = new List<WeakReference<INfsRevocableState>>();

        internal void Register(INfsRevocableState service)
        {
            ArgumentNullException.ThrowIfNull(service);
            lock (_SyncRoot)
            {
                _Services.Add(new WeakReference<INfsRevocableState>(service));
            }
        }

        internal IReadOnlyList<INfsRevocableState> Snapshot()
        {
            List<INfsRevocableState> live = new List<INfsRevocableState>();
            lock (_SyncRoot)
            {
                _Services.RemoveAll(static reference => !reference.TryGetTarget(out _));
                foreach (WeakReference<INfsRevocableState> reference in _Services)
                {
                    if (reference.TryGetTarget(out INfsRevocableState? service))
                    {
                        live.Add(service);
                    }
                }
            }

            return live;
        }
    }
}
