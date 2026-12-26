namespace OpenNFS.Server.Internal
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Calls the contracts a host file system may implement besides <see cref="Abstractions.INfsFileSystem"/>, with the caller,
    /// telemetry and the status the host chooses. The same code serves every protocol version.
    /// </summary>
    internal static class NfsHostExtensionCalls
    {
        /// <summary>
        /// Returns the rights the host grants, or every requested right when it does not implement
        /// <see cref="INfsAccessControl"/>.
        /// </summary>
        internal static async Task<NfsAccessRights> GetGrantedRightsAsync(
            OpenNfsServerSettings settings,
            string sourcePath,
            NfsPathKind pathKind,
            NfsAccessRights requestedRights,
            NfsAccessCheckReason reason,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(settings);
            INfsAccessControl? accessControl = settings.AccessControl;
            if (accessControl is null || requestedRights == NfsAccessRights.None)
            {
                return requestedRights;
            }

            NfsCheckAccessResponse? response = await OpenNfsServerInstrumentation.TrackBackendAsync(
                OpenNfsTelemetryNames.CapabilityAccessControl,
                "check_access",
                accessControl,
                NfsCallerContextScope.Attach(new NfsCheckAccessRequest(sourcePath, pathKind, requestedRights, reason, cancellationToken)),
                static (host, value) => host.CheckAccessAsync(value)).ConfigureAwait(false);
            if (response is null)
            {
                throw new InvalidOperationException("The host returned null instead of the rights on source path '" + sourcePath + "'.");
            }

            return response.GrantedRights & requestedRights;
        }

        /// <summary>
        /// Returns whether the host lets the caller open an existing file.
        /// </summary>
        /// <param name="settings">The server settings.</param>
        /// <param name="sourcePath">The file.</param>
        /// <param name="pathKind">The kind of the object.</param>
        /// <param name="shareAccess">The NFSv4 share access: bit 0 read, bit 1 write.</param>
        /// <param name="reclaim">Whether the open is a reclaim after a restart.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal static async Task<bool> MayOpenAsync(
            OpenNfsServerSettings settings,
            string sourcePath,
            NfsPathKind pathKind,
            uint shareAccess,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            NfsAccessRights requested =
                ((shareAccess & 1U) != 0U ? NfsAccessRights.Read : NfsAccessRights.None)
                | ((shareAccess & 2U) != 0U ? NfsAccessRights.Modify : NfsAccessRights.None);
            NfsAccessRights granted = await GetGrantedRightsAsync(
                settings,
                sourcePath,
                pathKind,
                requested,
                reclaim ? NfsAccessCheckReason.ReclaimOpen : NfsAccessCheckReason.Open,
                cancellationToken).ConfigureAwait(false);
            return granted == requested;
        }

        /// <summary>
        /// Returns the size and the free space the host reports, or null when it does not implement
        /// <see cref="INfsSpaceInformation"/>.
        /// </summary>
        internal static async Task<NfsGetSpaceResponse?> GetSpaceAsync(OpenNfsServerSettings settings, NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(target);
            INfsSpaceInformation? information = settings.SpaceInformation;
            if (information is null)
            {
                return null;
            }

            NfsGetSpaceResponse? response = await OpenNfsServerInstrumentation.TrackBackendAsync(
                OpenNfsTelemetryNames.CapabilitySpace,
                "get_space",
                information,
                NfsCallerContextScope.Attach(new NfsGetSpaceRequest(target.ExportPath, target.SourcePath, cancellationToken)),
                static (host, value) => host.GetSpaceAsync(value)).ConfigureAwait(false);
            return response ?? throw new InvalidOperationException("The host returned null instead of its free space.");
        }

        /// <summary>
        /// Creates a named pipe, a socket or a device.
        /// </summary>
        internal static Task<NfsCreatePathResponse> CreateSpecialFileAsync(INfsSpecialFiles specialFiles, NfsCreateSpecialFileRequest request)
        {
            return OpenNfsServerInstrumentation.TrackBackendAsync(
                OpenNfsTelemetryNames.CapabilitySpecialFiles,
                "create_special_file",
                specialFiles,
                NfsCallerContextScope.Attach(request),
                static (host, value) => host.CreateSpecialFileAsync(value));
        }
    }
}
