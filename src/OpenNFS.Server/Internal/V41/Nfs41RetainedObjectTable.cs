namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Calls RetainObjectAsync when NFSv4.1 open state first refers to an object of an INfsObjectIdentity host and
    /// ReleaseObjectAsync once no open state refers to it (after CLOSE, lease expiry or client removal), so an object
    /// unlinked while open stays usable until its last close.
    /// </summary>
    internal sealed class Nfs41RetainedObjectTable
    {
        private readonly Nfs41HostGateway _Host;
        private readonly Nfs41StateManager _State;
        private readonly Dictionary<string, Nfs41RetainedObject> _Retained = new Dictionary<string, Nfs41RetainedObject>(StringComparer.Ordinal);
        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private long _CheckedGeneration = -1;

        internal Nfs41RetainedObjectTable(Nfs41HostGateway host, Nfs41StateManager state)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(state);
            _Host = host;
            _State = state;
        }

        internal async Task RetainAsync(Nfs41ResolvedHandle handle, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(handle);
            if (!handle.OpaqueIdentity)
            {
                return;
            }

            string key = handle.FileKey;
            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_Retained.ContainsKey(key))
                {
                    return;
                }

                Nfs41RetainedObject retained = new Nfs41RetainedObject(handle.Target.ExportPath, handle.Target.SourcePath, handle.Identity);
                await _Host.RetainObjectAsync(retained.ExportPath, retained.SourcePath, retained.Identity, cancellationToken).ConfigureAwait(false);
                _Retained[key] = retained;
            }
            finally
            {
                _Gate.Release();
            }
        }

        internal async Task ReleaseUnreferencedAsync(CancellationToken cancellationToken)
        {
            long generation = _State.OpenStateRemovalGeneration;
            if (generation == Interlocked.Read(ref _CheckedGeneration))
            {
                return;
            }

            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Interlocked.Exchange(ref _CheckedGeneration, generation);
                List<string> released = new List<string>();
                foreach (KeyValuePair<string, Nfs41RetainedObject> pair in _Retained)
                {
                    if (!_State.HasOpenStateForFile(pair.Key))
                    {
                        released.Add(pair.Key);
                    }
                }

                for (int index = 0; index < released.Count; index++)
                {
                    Nfs41RetainedObject retained = _Retained[released[index]];
                    _Retained.Remove(released[index]);
                    await _Host.ReleaseObjectAsync(retained.ExportPath, retained.SourcePath, retained.Identity, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _Gate.Release();
            }
        }
    }
}
