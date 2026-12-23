namespace OpenNFS.Server.Internal.Telemetry
{
    using System;
    using System.Collections.Generic;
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
        private readonly Dictionary<string, int> _Retained = new Dictionary<string, int>(StringComparer.Ordinal);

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

        public async Task<NfsObjectReferenceResponse> RetainObjectAsync(NfsObjectReferenceRequest request)
        {
            NfsObjectReferenceResponse response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "retain_object", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.RetainObjectAsync(value)).ConfigureAwait(false);
            lock (_Retained)
            {
                _Retained[request.SourcePath] = _Retained.TryGetValue(request.SourcePath, out int count) ? count + 1 : 1;
            }

            return response;
        }

        public async Task<NfsObjectReferenceResponse> ReleaseObjectAsync(NfsObjectReferenceRequest request)
        {
            NfsObjectReferenceResponse response = await OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "release_object", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReleaseObjectAsync(value)).ConfigureAwait(false);
            lock (_Retained)
            {
                if (_Retained.TryGetValue(request.SourcePath, out int count))
                {
                    if (count <= 1)
                    {
                        _Retained.Remove(request.SourcePath);
                    }
                    else
                    {
                        _Retained[request.SourcePath] = count - 1;
                    }
                }
            }

            return response;
        }

        /// <summary>
        /// Reports whether the server holds a reference to the object (between RetainObjectAsync and ReleaseObjectAsync):
        /// an object opened inside an export whose last name may since have been removed.
        /// </summary>
        internal bool IsRetained(string sourcePath)
        {
            lock (_Retained)
            {
                return _Retained.ContainsKey(sourcePath);
            }
        }
    }
}
