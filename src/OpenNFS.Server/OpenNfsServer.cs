namespace OpenNFS.Server
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Internal.Delegations;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Immutable server wrapper that currently exposes validated configuration and export resolution state.
    /// </summary>
    public sealed class OpenNfsServer
    {
        private readonly NfsExportConfinement _Confinement;
        private readonly NfsDelegationListenerRegistry _DelegationListeners = new NfsDelegationListenerRegistry();

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsServer"/> class.
        /// </summary>
        /// <param name="settings">Validated server settings.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is null.</exception>
        public OpenNfsServer(OpenNfsServerSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Settings = settings;
            _Confinement = new NfsExportConfinement(settings);
        }

        /// <summary>
        /// Gets the immutable settings associated with this server wrapper.
        /// </summary>
        public OpenNfsServerSettings Settings { get; }

        /// <summary>
        /// Gets the optional capability catalog associated with this server wrapper.
        /// </summary>
        public NfsServerCapabilities Capabilities
        {
            get
            {
                return Settings.Capabilities;
            }
        }

        /// <summary>
        /// Gets the protocol listeners that hold delegations for this server.
        /// </summary>
        internal NfsDelegationListenerRegistry DelegationListeners => _DelegationListeners;

        /// <summary>
        /// Gets the protocol services that hold NFSv4 opens and locks for this server.
        /// </summary>
        internal NfsRevocableStateRegistry RevocableStates { get; } = new NfsRevocableStateRegistry();

        /// <summary>
        /// Takes one open away from an NFSv4 client, with the locks taken through it, as an administrator may (RFC 7530 Section
        /// 9.8, RFC 8881 Section 8.5): in this server's memory, in the state store, and with the host's lock manager.
        /// </summary>
        /// <remarks>
        /// The client is told when it next uses the state: with <c>NFS4ERR_ADMIN_REVOKED</c>, and over NFSv4.1 and 4.2 also with
        /// <c>SEQ4_STATUS_ADMIN_STATE_REVOKED</c> in every <c>SEQUENCE</c> reply until it has freed the stateids. It may open the
        /// file again at once: revocation does not lock a client out. Call it on the instance that serves the client
        /// (<see cref="State.NfsStateOpen.InstanceId"/>); on another it finds nothing. Thread safe.
        /// </remarks>
        /// <param name="openKey">The open's key in the state store (<see cref="State.NfsStateOpen.OpenKey"/>).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>What was revoked; nothing when this server does not hold the open.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="openKey"/> is null or empty.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the state store could not be written; the client has lost the state.</exception>
        public Task<NfsStateRevocationResult> RevokeOpenAsync(string openKey, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(openKey);
            return RevokeAsync(NfsStateRevocation.Open(openKey), cancellationToken);
        }

        /// <summary>
        /// Takes the byte-range locks of one lock owner on one file away from an NFSv4 client, every range of them: they share one
        /// stateid. The open stays. See <see cref="RevokeOpenAsync"/> for what the client is told. Locks of NFSv3 clients (NLM) are
        /// not found here; NLM cannot tell a client that a lock is gone.
        /// </summary>
        /// <param name="clientKey">The client's key in the state store (<see cref="State.NfsStateLock.ClientKey"/>).</param>
        /// <param name="owner">The lock owner (<see cref="State.NfsStateLock.Owner"/>).</param>
        /// <param name="fileKey">The file's key (<see cref="State.NfsStateLock.FileKey"/>).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>What was revoked; nothing when this server does not hold such a lock.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="owner"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a key is null or empty.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the state store could not be written; the client has lost the state.</exception>
        public Task<NfsStateRevocationResult> RevokeLocksAsync(string clientKey, NfsLockOwner owner, string fileKey, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(clientKey);
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentException.ThrowIfNullOrEmpty(fileKey);
            return RevokeAsync(NfsStateRevocation.Locks(clientKey, NfsLockHolderDescription.CreateOwnerKey(owner), fileKey), cancellationToken);
        }

        /// <summary>
        /// Takes every open, lock and delegation away from an NFSv4 client. Its client ID, sessions and lease stay, so it can go on
        /// and open files again. See <see cref="RevokeOpenAsync"/> for what the client is told.
        /// </summary>
        /// <param name="clientKey">The client's key in the state store (<see cref="State.NfsStateClient.ClientKey"/>).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>What was revoked; nothing when this server does not serve the client.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="clientKey"/> is null or empty.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the state store could not be written; the client has lost the state.</exception>
        public Task<NfsStateRevocationResult> RevokeClientAsync(string clientKey, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(clientKey);
            return RevokeAsync(NfsStateRevocation.Client(clientKey), cancellationToken);
        }

        private async Task<NfsStateRevocationResult> RevokeAsync(NfsStateRevocation revocation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int opens = 0;
            int locks = 0;
            int delegations = 0;
            foreach (INfsRevocableState service in RevocableStates.Snapshot())
            {
                NfsStateRevocationResult result = await service.RevokeAsync(revocation, cancellationToken).ConfigureAwait(false);
                opens += result.Opens;
                locks += result.Locks;
                delegations += result.Delegations;
            }

            return new NfsStateRevocationResult(opens, locks, delegations);
        }

        /// <summary>
        /// Recalls the delegations held on a file before the host changes it outside this server: through another
        /// protocol (SMB, S3, local access) or on another node (RFC 8881 Section 10.2: such an operation must not proceed
        /// until every conflicting delegation is returned or revoked). Every NFSv4 listener of this server marks its
        /// conflicting delegations for recall and sends CB_RECALL; the state store records a recall request for the
        /// delegations of other instances (<see cref="State.INfsStateStore.RequestDelegationRecallAsync"/>).
        /// </summary>
        /// <remarks>
        /// The call does not wait for the delegations to be returned. Call it again until <see cref="NfsDelegationRecallResult.IsClear"/>
        /// is true (each call keeps the same recalls going and starts none twice), or proceed once the recall timeout has
        /// passed: a delegation that is not returned is revoked one <see cref="NfsDelegationSettings.GetEffectiveRecallTimeout"/>
        /// after its recall. A <see cref="NfsDelegationRecallReason.Read"/> change recalls write delegations only; every
        /// other reason recalls read and write delegations. Thread safe. Returns a clear result when delegations are disabled.
        /// </remarks>
        /// <param name="target">The file about to change.</param>
        /// <param name="reason">Why; recorded in the host notification (<see cref="Abstractions.Capabilities.INfsDelegations.RecallDelegationAsync"/>).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of conflicting delegations still outstanding here and on other instances.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the target has no source path.</exception>
        public async Task<NfsDelegationRecallResult> RecallDelegationsAsync(
            NfsFileHandleTarget target,
            NfsDelegationRecallReason reason,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentException.ThrowIfNullOrEmpty(target.SourcePath, nameof(target));
            cancellationToken.ThrowIfCancellationRequested();
            if (!Settings.DelegationsEnabled)
            {
                return new NfsDelegationRecallResult(0, 0);
            }

            int local = 0;
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                local += await listeners[index].RecallForExternalChangeAsync(target, reason, cancellationToken).ConfigureAwait(false);
            }

            string fileKey = State.NfsStateFileKeys.Create(target, Settings.UsesOpaqueIdentity);
            IReadOnlyList<State.NfsStateDelegation> remote = await Settings.State.ResolvedStore.RequestDelegationRecallAsync(
                fileKey,
                Settings.State.InstanceId,
                reason == NfsDelegationRecallReason.Read ? State.NfsStateIoKind.Read : State.NfsStateIoKind.Write,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
            return new NfsDelegationRecallResult(local, remote.Count);
        }

        /// <summary>
        /// Processes the recall requests that other instances sharing the state store recorded for delegations granted
        /// here, sending CB_RECALL for each. The NFSv4 listeners already poll the store every
        /// <see cref="NfsDelegationSettings.RemoteRecallPollInterval"/>; a host that learns of a request sooner (a store
        /// notification) can call this to recall at once. Thread safe.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when every listener has read the requests.</returns>
        public async Task ProcessDelegationRecallRequestsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                await listeners[index].ProcessRemoteRecallRequestsAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Recalls the delegations that the other NFSv4 listeners of this server hold on a file and that conflict with an
        /// operation <paramref name="requester"/> is about to perform: each listener keeps its own clients, so a client of
        /// one listener is another client to every other listener (RFC 7530 10.4.4, RFC 8881 10.4.4).
        /// </summary>
        /// <returns>The number of conflicting delegations still outstanding on the other listeners.</returns>
        internal async Task<int> RecallOtherListenersAsync(
            INfsDelegationListener requester,
            NfsFileHandleTarget target,
            bool writeDelegationsOnly,
            NfsDelegationRecallReason reason,
            CancellationToken cancellationToken)
        {
            int outstanding = 0;
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                if (!ReferenceEquals(listeners[index], requester))
                {
                    outstanding += await listeners[index].RecallForOtherListenerAsync(target, writeDelegationsOnly, reason, cancellationToken).ConfigureAwait(false);
                }
            }

            return outstanding;
        }

        /// <summary>
        /// Gets a value indicating whether any NFSv4 listener of this server other than <paramref name="requester"/> holds a
        /// delegation now.
        /// </summary>
        internal bool OtherListenersHoldDelegations(INfsDelegationListener requester)
        {
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                if (!ReferenceEquals(listeners[index], requester) && listeners[index].HoldsDelegations)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gets a value indicating whether the clients of the other NFSv4 listeners of this server hold state on a file
        /// that a delegation of <paramref name="kind"/> granted by <paramref name="requester"/> would conflict with.
        /// </summary>
        internal bool OtherListenersConflictWithGrant(INfsDelegationListener requester, NfsFileHandleTarget target, NfsDelegationKind kind)
        {
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                if (!ReferenceEquals(listeners[index], requester) && listeners[index].ConflictsWithGrant(target, kind))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Runs one pass of every delegation listener now: callback probes, due recalls, and revocations.
        /// </summary>
        internal async Task RunDelegationPassAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<INfsDelegationListener> listeners = _DelegationListeners.Snapshot();
            for (int index = 0; index < listeners.Count; index++)
            {
                await listeners[index].RunOnceAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Creates or reuses a stable filehandle for a host-visible target.
        /// </summary>
        /// <param name="target">Filehandle target to encode.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The created or reused stable filehandle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> is null.</exception>
        public Task<NfsFileHandle> CreateFileHandleAsync(NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(target);
            return CreateFileHandleCoreAsync(new NfsCreateFileHandleRequest(target, cancellationToken));
        }

        /// <summary>
        /// Creates or reuses a stable filehandle using an explicit request context.
        /// </summary>
        /// <param name="request">Request context for the filehandle-creation operation.</param>
        /// <returns>The response context containing the created or reused stable filehandle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the configured filehandle provider returns null.</exception>
        public async Task<NfsCreateFileHandleResponse> CreateFileHandleAsync(NfsCreateFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            NfsCreateFileHandleResponse? response =
                await OpenNfsServerInstrumentation.TrackBackendAsync(
                    OpenNfsTelemetryNames.CapabilityFileHandles,
                    "create",
                    Settings.FileHandleProvider,
                    NfsCallerContextScope.Attach(request),
                    static (provider, value) => provider.CreateAsync(value)).ConfigureAwait(false);

            if (response is null)
            {
                throw new InvalidOperationException("The configured filehandle provider returned null instead of a filehandle response.");
            }

            return response;
        }

        /// <summary>
        /// Resolves a previously created server-side filehandle.
        /// </summary>
        /// <param name="fileHandle">Filehandle to resolve.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The filehandle resolution result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fileHandle"/> is null.</exception>
        public Task<NfsFileHandleResolution> ResolveFileHandleAsync(NfsFileHandle fileHandle, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(fileHandle);
            return ResolveFileHandleCoreAsync(new NfsResolveFileHandleRequest(fileHandle, cancellationToken));
        }

        /// <summary>
        /// Resolves a previously created server-side filehandle using an explicit request context. A handle whose target
        /// lies outside every configured export resolves as not found, whatever the provider answered: its source path
        /// must be inside a configured export (for <c>INfsObjectIdentity</c>
        /// hosts as the host's <c>CheckExportMembershipAsync</c> says; for <c>LocalNfsFileSystem</c> by canonical real
        /// path; otherwise by path components). Every protocol answers such a handle as stale.
        /// </summary>
        /// <param name="request">Request context for the filehandle-resolution operation.</param>
        /// <returns>The response context containing the filehandle resolution result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the configured filehandle provider returns null.</exception>
        public async Task<NfsResolveFileHandleResponse> ResolveFileHandleAsync(NfsResolveFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            NfsResolveFileHandleResponse? response =
                await OpenNfsServerInstrumentation.TrackBackendAsync(
                    OpenNfsTelemetryNames.CapabilityFileHandles,
                    "resolve",
                    Settings.FileHandleProvider,
                    NfsCallerContextScope.Attach(request),
                    static (provider, value) => provider.ResolveAsync(value)).ConfigureAwait(false);

            if (response is null)
            {
                throw new InvalidOperationException("The configured filehandle provider returned null instead of a filehandle-resolution response.");
            }

            NfsFileHandleResolution resolution = response.Resolution;
            if (resolution.Found
                && (resolution.Target is null
                    || !await _Confinement.IsConfinedAsync(resolution.Target, request.CancellationToken).ConfigureAwait(false)))
            {
                return new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false));
            }

            return response;
        }

        /// <summary>
        /// Resolves and validates the exports exposed by the configured host surface.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The validated export definitions.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the configured export provider returns invalid entries, duplicate export paths, missing source paths, or non-directory source paths.
        /// </exception>
        public async Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken)
        {
            NfsGetExportsResponse response =
                await GetExportsAsync(new NfsGetExportsRequest(cancellationToken)).ConfigureAwait(false);

            return response.Exports;
        }

        /// <summary>
        /// Resolves and validates the exports exposed by the configured host surface using an explicit request context.
        /// </summary>
        /// <param name="request">Request context for the export-resolution operation.</param>
        /// <returns>The response context containing the validated export definitions.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the configured export provider returns invalid entries, duplicate export paths, missing source paths, or non-directory source paths.
        /// </exception>
        public async Task<NfsGetExportsResponse> GetExportsAsync(NfsGetExportsRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            NfsGetExportsResponse? providerResponse =
                await OpenNfsServerInstrumentation.TrackBackendAsync(
                    OpenNfsTelemetryNames.CapabilityExports,
                    "get_exports",
                    Settings.ExportProvider,
                    NfsCallerContextScope.Attach(request),
                    static (provider, value) => provider.GetExportsAsync(value)).ConfigureAwait(false);

            if (providerResponse is null)
            {
                throw new InvalidOperationException("The configured export provider returned null instead of an export response.");
            }

            HashSet<string> exportPaths = new HashSet<string>(StringComparer.Ordinal);
            List<OpenNfsExportDefinition> validatedExports = new List<OpenNfsExportDefinition>(providerResponse.Exports.Count);

            foreach (OpenNfsExportDefinition? exportDefinition in providerResponse.Exports)
            {
                request.CancellationToken.ThrowIfCancellationRequested();

                if (exportDefinition is null)
                {
                    throw new InvalidOperationException("The configured export provider returned a null export definition.");
                }

                if (!exportPaths.Add(exportDefinition.ExportPath))
                {
                    throw new InvalidOperationException("The configured export path '" + exportDefinition.ExportPath + "' was returned more than once.");
                }

                NfsGetPathInfoResponse? pathInfoResponse =
                    await Settings.InstrumentedFileSystem.GetPathInfoAsync(
                        new NfsGetPathInfoRequest(exportDefinition.SourcePath, request.CancellationToken)).ConfigureAwait(false);

                if (pathInfoResponse is null)
                {
                    throw new InvalidOperationException("The configured file system returned null instead of a path-info response for source path '" + exportDefinition.SourcePath + "'.");
                }

                NfsPathInfo pathInfo = pathInfoResponse.PathInfo;

                if (!pathInfo.Exists)
                {
                    throw new InvalidOperationException("The configured export '" + exportDefinition.ExportPath + "' maps to missing source path '" + exportDefinition.SourcePath + "'.");
                }

                if (pathInfo.Kind != NfsPathKind.Directory)
                {
                    throw new InvalidOperationException(
                        "The configured export '" + exportDefinition.ExportPath + "' must map to a directory source path, but '" + exportDefinition.SourcePath + "' resolved as " + GetPathKindDescription(pathInfo.Kind) + ".");
                }

                validatedExports.Add(exportDefinition);
            }

            return new NfsGetExportsResponse(validatedExports);
        }

        private async Task<NfsFileHandle> CreateFileHandleCoreAsync(NfsCreateFileHandleRequest request)
        {
            NfsCreateFileHandleResponse response = await CreateFileHandleAsync(request).ConfigureAwait(false);
            return response.FileHandle;
        }

        private async Task<NfsFileHandleResolution> ResolveFileHandleCoreAsync(NfsResolveFileHandleRequest request)
        {
            NfsResolveFileHandleResponse response = await ResolveFileHandleAsync(request).ConfigureAwait(false);
            return response.Resolution;
        }

        private static string GetPathKindDescription(NfsPathKind pathKind)
        {
            return pathKind switch
            {
                NfsPathKind.Directory => "a directory",
                NfsPathKind.File => "a file",
                NfsPathKind.SymbolicLink => "a symbolic link",
                NfsPathKind.Other => "an unsupported path kind",
                _ => "a missing path",
            };
        }
    }
}
