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
        internal Nfs41CompoundEnvironment(Nfs41RequestContext request, uint minorVersion, Nfs41AttributeOptions attributeOptions, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(attributeOptions);
            Request = request;
            MinorVersion = minorVersion;
            AttributeOptions = attributeOptions;
            CancellationToken = cancellationToken;
        }

        /// <summary>The COMPOUND's minor version: 1, or 2 (RFC 7862, which keeps every NFSv4.1 rule).</summary>
        internal uint MinorVersion { get; }

        /// <summary>The attribute options for this minor version (what supported_attrs reports).</summary>
        internal Nfs41AttributeOptions AttributeOptions { get; }

        /// <summary>The minor version as the telemetry label of each operation span.</summary>
        internal string MinorVersionName => MinorVersion == 2U ? "2" : "1";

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
