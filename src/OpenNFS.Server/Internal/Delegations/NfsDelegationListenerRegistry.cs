namespace OpenNFS.Server.Internal.Delegations
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The protocol listeners of one <see cref="OpenNfsServer"/> that hold delegations. Listeners are held weakly, so a
    /// listener that is stopped and collected drops out. Thread safe.
    /// </summary>
    internal sealed class NfsDelegationListenerRegistry
    {
        private readonly object _SyncRoot = new object();
        private readonly List<WeakReference<INfsDelegationListener>> _Listeners = new List<WeakReference<INfsDelegationListener>>();

        internal void Register(INfsDelegationListener listener)
        {
            ArgumentNullException.ThrowIfNull(listener);
            lock (_SyncRoot)
            {
                _Listeners.Add(new WeakReference<INfsDelegationListener>(listener));
            }
        }

        internal IReadOnlyList<INfsDelegationListener> Snapshot()
        {
            List<INfsDelegationListener> live = new List<INfsDelegationListener>();
            lock (_SyncRoot)
            {
                for (int index = _Listeners.Count - 1; index >= 0; index--)
                {
                    if (_Listeners[index].TryGetTarget(out INfsDelegationListener? listener))
                    {
                        live.Add(listener);
                    }
                    else
                    {
                        _Listeners.RemoveAt(index);
                    }
                }
            }

            live.Reverse();
            return live;
        }
    }
}
