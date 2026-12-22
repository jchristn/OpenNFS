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
    /// Decorates a host-supplied <see cref="INfsDirectoryPaging"/> with backend telemetry and caller-context attachment.
    /// </summary>
    /// <remarks>Thread safe when the decorated instance is.</remarks>
    internal sealed class TelemetryNfsDirectoryPaging : INfsDirectoryPaging
    {
        private const string Capability = OpenNfsTelemetryNames.CapabilityFileSystem;

        private readonly INfsDirectoryPaging _Inner;

        internal TelemetryNfsDirectoryPaging(INfsDirectoryPaging inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _Inner = inner;
        }

        public Task<NfsReadDirectoryPageResponse> ReadDirectoryPageAsync(NfsReadDirectoryPageRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(Capability, "read_directory_page", _Inner, NfsCallerContextScope.Attach(request), static (host, value) => host.ReadDirectoryPageAsync(value));
        }
    }
}
