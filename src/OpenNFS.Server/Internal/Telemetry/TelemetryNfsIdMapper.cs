namespace OpenNFS.Server.Internal.Telemetry
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Decorates a host-supplied <see cref="INfsIdMapper"/> so every call records an <c>opennfs.server.backend.duration</c>
    /// measurement and a <c>&lt;capability&gt; &lt;operation&gt;</c> span. Protocol handlers call through this decorator; the public
    /// settings and capability properties keep returning the host's original instance.
    /// </summary>
    /// <remarks>Thread safe when the decorated instance is.</remarks>
    internal sealed class TelemetryNfsIdMapper : INfsIdMapper
    {
        private const string Capability = OpenNfsTelemetryNames.CapabilityIdMapper;

        private readonly INfsIdMapper _Inner;

        internal TelemetryNfsIdMapper(INfsIdMapper inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _Inner = inner;
        }

        internal INfsIdMapper Inner => _Inner;

        public Task<NfsGetIdentityResponse> GetIdentityAsync(NfsGetIdentityRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "get_identity", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.GetIdentityAsync(value));
        }

        public Task<NfsSetIdentityResponse> SetIdentityAsync(NfsSetIdentityRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "set_identity", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.SetIdentityAsync(value));
        }
    }
}
