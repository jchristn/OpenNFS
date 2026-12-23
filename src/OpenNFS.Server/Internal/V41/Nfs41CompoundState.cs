namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Per-COMPOUND evaluation state: the current and saved filehandles and the current and saved stateids
    /// (RFC 8881 Section 16.2.3.1.2).
    /// </summary>
    internal sealed class Nfs41CompoundState
    {
        private Nfs41ResolvedHandle? _CurrentHandle;
        private Nfs41ResolvedHandle? _SavedHandle;
        private stateid4? _CurrentStateId;
        private stateid4? _SavedStateId;

        internal Nfs41ResolvedHandle? CurrentHandle => _CurrentHandle;

        internal Nfs41ResolvedHandle? SavedHandle => _SavedHandle;

        internal stateid4? CurrentStateId => _CurrentStateId;

        /// <summary>The stateid saved with the saved filehandle by SAVEFH (RFC 8881 16.2.3.1.2).</summary>
        internal stateid4? SavedStateId => _SavedStateId;

        internal void SetCurrentHandle(Nfs41ResolvedHandle handle)
        {
            ArgumentNullException.ThrowIfNull(handle);

            // RFC 8881 16.2.3.1.2: an operation that changes the current filehandle without setting a
            // current stateid leaves the current stateid invalid.
            _CurrentHandle = handle;
            _CurrentStateId = null;
        }

        /// <summary>
        /// Consumes the current filehandle, as SECINFO and SECINFO_NO_NAME do on success (RFC 8881 2.6.3.1.1.8).
        /// </summary>
        internal void ClearCurrentHandle()
        {
            _CurrentHandle = null;
            _CurrentStateId = null;
        }

        internal void ReplaceCurrentHandleInfo(Nfs41ResolvedHandle handle)
        {
            ArgumentNullException.ThrowIfNull(handle);
            _CurrentHandle = handle;
        }

        internal bool TryGetCurrentHandle(out Nfs41ResolvedHandle? handle)
        {
            handle = _CurrentHandle;
            return handle is not null;
        }

        internal void SetCurrentStateId(stateid4 stateId)
        {
            ArgumentNullException.ThrowIfNull(stateId);
            _CurrentStateId = new stateid4 { seqid = stateId.seqid, other = (byte[])(stateId.other ?? Array.Empty<byte>()).Clone() };
        }

        internal void ClearCurrentStateId()
        {
            _CurrentStateId = null;
        }

        internal bool SaveCurrent()
        {
            if (_CurrentHandle is null)
            {
                return false;
            }

            _SavedHandle = _CurrentHandle;
            _SavedStateId = _CurrentStateId;
            return true;
        }

        internal bool RestoreSaved()
        {
            if (_SavedHandle is null)
            {
                return false;
            }

            _CurrentHandle = _SavedHandle;
            _CurrentStateId = _SavedStateId;
            return true;
        }
    }
}
