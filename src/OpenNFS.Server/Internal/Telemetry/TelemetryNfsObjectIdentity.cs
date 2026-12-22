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
    /// Decorates a host-supplied <see cref="INfsObjectIdentity"/> with backend telemetry and caller-context attachment.
    /// </summary>
    /// <remarks>Thread safe when the decorated instance is.</remarks>
    internal sealed class TelemetryNfsObjectIdentity : INfsObjectIdentity
    {
        private const string Capability = OpenNfsTelemetryNames.CapabilityFileSystem;

        private readonly INfsObjectIdentity _Inner;

        internal TelemetryNfsObjectIdentity(INfsObjectIdentity inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _Inner = inner;
        }

        public Task<NfsGetParentResponse> GetParentAsync(NfsGetParentRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "get_parent", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.GetParentAsync(value));
        }

        public Task<NfsCheckExportMembershipResponse> CheckExportMembershipAsync(NfsCheckExportMembershipRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "check_export_membership", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.CheckExportMembershipAsync(value));
        }

        public Task<NfsObjectReferenceResponse> RetainObjectAsync(NfsObjectReferenceRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "retain_object", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.RetainObjectAsync(value));
        }

        public Task<NfsObjectReferenceResponse> ReleaseObjectAsync(NfsObjectReferenceRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "release_object", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReleaseObjectAsync(value));
        }
    }
}
