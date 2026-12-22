namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The evaluation environment of one COMPOUND: caller, session, filehandles and stateids.
    /// </summary>
    internal sealed class Nfs41CompoundEnvironment
    {
        internal Nfs41CompoundEnvironment(Nfs41RequestContext request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            Request = request;
            CancellationToken = cancellationToken;
        }

        internal Nfs41RequestContext Request { get; }

        internal Nfs41CompoundState State { get; } = new Nfs41CompoundState();

        internal Nfs41SessionRecord? Session { get; set; }

        internal Nfs41ClientRecord? Client => Session?.Client;

        internal CancellationToken CancellationToken { get; }

        internal bool IsLastOperation { get; set; }

        /// <summary>
        /// Substitutes the current stateid for the current-stateid marker (RFC 8881 16.2.3.1.2).
        /// Returns null when the marker is used and no current stateid is set.
        /// </summary>
        internal stateid4? ResolveStateIdArgument(stateid4? stateId)
        {
            if (!Nfs41StateManager.IsCurrentStateIdMarker(stateId))
            {
                return stateId;
            }

            return State.CurrentStateId;
        }
    }
}
