namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// The per-server collaborators every NFSv4.1 operation handler shares.
    /// </summary>
    internal sealed class Nfs41OperationServices
    {
        internal Nfs41OperationServices(OpenNfsServer server, Nfs41ServerOptions options, Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(options);
            Options = options;
            Host = new Nfs41HostGateway(server);
            State = new Nfs41StateManager(options.StateOptions, server.Settings.State, utcNow);
            server.Settings.RemovedFiles?.Register(State);
            Delegations = new Nfs41DelegationService(server, State);
            DelegationOperations = new Nfs41DelegationOperations(this);
            Handles = new Nfs41HandleResolver(Host);
            RetainedObjects = new Nfs41RetainedObjectTable(Host, State);
            AttributeOptions = new Nfs41AttributeOptions(
                (uint)Math.Max(1.0, Math.Ceiling(options.StateOptions.LeaseTime.TotalSeconds)),
                options.MaximumReadSize,
                options.MaximumWriteSize,
                server.Settings.FileHandlesArePersistent);
            _MinorVersion2AttributeOptions = AttributeOptions.WithMinorVersion(2U);
            _Server = server;
        }

        private readonly OpenNfsServer _Server;
        private readonly Nfs41AttributeOptions _MinorVersion2AttributeOptions;

        internal State.NfsRemovedFileCoordinator? RemovedFiles => _Server.Settings.RemovedFiles;

        internal OpenNfsServerSettings Settings => _Server.Settings;

        /// <summary>
        /// Releases host object references and removed files that no open state refers to any more.
        /// </summary>
        internal async Task ReleaseUnreferencedAsync(CancellationToken cancellationToken)
        {
            await RetainedObjects.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
            if (_Server.Settings.RemovedFiles is not null)
            {
                await _Server.Settings.RemovedFiles.ReleaseUnreferencedAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        internal Nfs41ServerOptions Options { get; }

        internal Nfs41HostGateway Host { get; }

        internal Nfs41StateManager State { get; }

        internal Nfs41DelegationService Delegations { get; }

        internal OpenNfsServer ServerInstance => _Server;

        internal Nfs41DelegationOperations DelegationOperations { get; }

        internal Nfs41RetainedObjectTable RetainedObjects { get; }

        internal Nfs41HandleResolver Handles { get; }

        internal Nfs41AttributeOptions AttributeOptions { get; }

        internal OpenNfsServer Server => _Server;

        /// <summary>
        /// Gets the attribute options for a COMPOUND of the given minor version (RFC 7862 Section 12: minor version 2 adds
        /// attributes).
        /// </summary>
        internal Nfs41AttributeOptions GetAttributeOptions(uint minorVersion)
        {
            return minorVersion >= 2U ? _MinorVersion2AttributeOptions : AttributeOptions;
        }

        /// <summary>
        /// Gets the write verifier for WRITE and COMMIT (RFC 8881 18.32.3 and 18.3.3): the server-wide value shared with
        /// NFSv3 and NFSv4.0, which the host can supply and which changes only when the server instance restarts.
        /// </summary>
        internal byte[] WriteVerifier => _Server.Settings.GetWriteVerifierBytes();
    }
}
