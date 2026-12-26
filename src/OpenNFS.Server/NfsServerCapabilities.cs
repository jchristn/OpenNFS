namespace OpenNFS.Server
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.Internal.Telemetry;
    using OpenNFS.Server.State;

    /// <summary>
    /// Immutable catalog of optional host capabilities exposed by a configured server.
    /// </summary>
    public sealed class NfsServerCapabilities
    {
        private readonly NfsCapabilityKind[] _AdvertisedCapabilities;
        private INfsLocking? _TrackedLocking;
        private INfsLocking? _ServerArbitratedLocking;
        private INfsAcls? _TrackedAcls;
        private INfsDelegations? _TrackedDelegations;
        private INfsCopyClone? _TrackedCopyClone;
        private INfsSparse? _TrackedSparse;
        private INfsIdMapper? _TrackedIdMapper;
        private INfsAttributeMutation? _TrackedAttributeMutation;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsServerCapabilities"/> class.
        /// </summary>
        /// <param name="locking">Optional locking capability contract.</param>
        /// <param name="acls">Optional ACL capability contract.</param>
        /// <param name="delegations">Optional delegations capability contract.</param>
        /// <param name="copyClone">Optional copy and clone capability contract.</param>
        /// <param name="sparse">Optional sparse-file capability contract.</param>
        /// <param name="idMapper">Optional identity-mapping capability contract.</param>
        public NfsServerCapabilities(
            INfsLocking? locking = null,
            INfsAcls? acls = null,
            INfsDelegations? delegations = null,
            INfsCopyClone? copyClone = null,
            INfsSparse? sparse = null,
            INfsIdMapper? idMapper = null)
        {
            Locking = locking;
            Acls = acls;
            Delegations = delegations;
            CopyClone = copyClone;
            Sparse = sparse;
            IdMapper = idMapper;
            _AdvertisedCapabilities = BuildAdvertisedCapabilities();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsServerCapabilities"/> class including the attribute-mutation capability.
        /// </summary>
        /// <param name="locking">Optional locking capability contract.</param>
        /// <param name="acls">Optional ACL capability contract.</param>
        /// <param name="delegations">Optional delegations capability contract.</param>
        /// <param name="copyClone">Optional copy and clone capability contract.</param>
        /// <param name="sparse">Optional sparse-file capability contract.</param>
        /// <param name="idMapper">Optional identity-mapping capability contract.</param>
        /// <param name="attributeMutation">Optional attribute-mutation (SETATTR) capability contract.</param>
        public NfsServerCapabilities(
            INfsLocking? locking,
            INfsAcls? acls,
            INfsDelegations? delegations,
            INfsCopyClone? copyClone,
            INfsSparse? sparse,
            INfsIdMapper? idMapper,
            INfsAttributeMutation? attributeMutation)
        {
            Locking = locking;
            Acls = acls;
            Delegations = delegations;
            CopyClone = copyClone;
            Sparse = sparse;
            IdMapper = idMapper;
            AttributeMutation = attributeMutation;
            _AdvertisedCapabilities = BuildAdvertisedCapabilities();
        }

        /// <summary>
        /// Gets the configured locking capability contract, if one is available.
        /// </summary>
        public INfsLocking? Locking { get; }

        /// <summary>
        /// Gets the configured ACL capability contract, if one is available.
        /// </summary>
        public INfsAcls? Acls { get; }

        /// <summary>
        /// Gets the configured delegations capability contract, if one is available.
        /// </summary>
        public INfsDelegations? Delegations { get; }

        /// <summary>
        /// Gets the configured copy and clone capability contract, if one is available.
        /// </summary>
        public INfsCopyClone? CopyClone { get; }

        /// <summary>
        /// Gets the configured sparse-file capability contract, if one is available.
        /// </summary>
        public INfsSparse? Sparse { get; }

        /// <summary>
        /// Gets the configured identity-mapping capability contract, if one is available.
        /// </summary>
        public INfsIdMapper? IdMapper { get; }

        /// <summary>
        /// Gets the configured attribute-mutation (SETATTR size, timestamps, and mode) capability contract, if one is available.
        /// </summary>
        public INfsAttributeMutation? AttributeMutation { get; }

        internal NfsStateSettings? StateSettings { get; set; }

        internal bool UsesOpaqueIdentity { get; set; }

        internal Internal.State.NfsRemovedFileCoordinator? RemovedFiles { get; set; }

        internal INfsLocking? TrackedLocking => _TrackedLocking ??= Locking is null
            ? null
            : StateSettings is null
                ? new TelemetryNfsLocking(Locking)
                : new StateStoreNfsLocking(Locking is GrantAllNfsLocking ? Locking : new TelemetryNfsLocking(Locking), StateSettings, UsesOpaqueIdentity, RemovedFiles);

        /// <summary>
        /// Gets the locking the NFSv4.0 server uses: the host's (<see cref="TrackedLocking"/>) when it implements
        /// <see cref="INfsLocking"/>, otherwise locks the server arbitrates itself (through the state store when state settings are configured).
        /// </summary>
        internal INfsLocking? ProtocolLocking => TrackedLocking ?? (_ServerArbitratedLocking ??= StateSettings is null
            ? CreateServerArbitratedLocking()
            : new StateStoreNfsLocking(CreateServerArbitratedLocking(), StateSettings, UsesOpaqueIdentity));

        private ServerArbitratedNfsLocking CreateServerArbitratedLocking()
        {
            // The lock table is keyed by source path; the removed-file coordinator moves it when a locked file is renamed
            // or kept at a retained path, and keeps a removed file while it is locked.
            ServerArbitratedNfsLocking locking = new ServerArbitratedNfsLocking();
            RemovedFiles?.Register(locking);
            return locking;
        }

        internal INfsAcls? TrackedAcls => _TrackedAcls ??= Acls is null ? null : new TelemetryNfsAcls(Acls);

        internal INfsDelegations? TrackedDelegations => _TrackedDelegations ??= Delegations is null ? null : new TelemetryNfsDelegations(Delegations);

        internal INfsCopyClone? TrackedCopyClone => _TrackedCopyClone ??= CopyClone is null ? null : new TelemetryNfsCopyClone(CopyClone);

        internal INfsSparse? TrackedSparse => _TrackedSparse ??= Sparse is null ? null : new TelemetryNfsSparse(Sparse);

        internal INfsIdMapper? TrackedIdMapper => _TrackedIdMapper ??= IdMapper is null ? null : new TelemetryNfsIdMapper(IdMapper);

        internal INfsAttributeMutation? TrackedAttributeMutation => _TrackedAttributeMutation ??= AttributeMutation is null ? null : new TelemetryNfsAttributeMutation(AttributeMutation);

        /// <summary>
        /// Gets the ordered list of advertised optional capabilities.
        /// </summary>
        public IReadOnlyList<NfsCapabilityKind> AdvertisedCapabilities
        {
            get
            {
                return _AdvertisedCapabilities;
            }
        }

        /// <summary>
        /// Determines whether a given optional capability is available.
        /// </summary>
        /// <param name="capabilityKind">Capability to evaluate.</param>
        /// <returns>True when the capability is available; otherwise false.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="capabilityKind"/> is outside the defined enum range.</exception>
        public bool Supports(NfsCapabilityKind capabilityKind)
        {
            return capabilityKind switch
            {
                NfsCapabilityKind.Locking => Locking is not null,
                NfsCapabilityKind.Acls => Acls is not null,
                NfsCapabilityKind.Delegations => Delegations is not null,
                NfsCapabilityKind.CopyClone => CopyClone is not null,
                NfsCapabilityKind.SparseFiles => Sparse is not null,
                NfsCapabilityKind.IdMapping => IdMapper is not null,
                NfsCapabilityKind.AttributeMutation => AttributeMutation is not null,
                _ => throw new ArgumentOutOfRangeException(nameof(capabilityKind), capabilityKind, "The requested capability kind is not defined."),
            };
        }

        private NfsCapabilityKind[] BuildAdvertisedCapabilities()
        {
            List<NfsCapabilityKind> advertisedCapabilities = new List<NfsCapabilityKind>();

            if (Locking is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.Locking);
            }

            if (Acls is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.Acls);
            }

            if (Delegations is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.Delegations);
            }

            if (CopyClone is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.CopyClone);
            }

            if (Sparse is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.SparseFiles);
            }

            if (IdMapper is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.IdMapping);
            }

            if (AttributeMutation is not null)
            {
                advertisedCapabilities.Add(NfsCapabilityKind.AttributeMutation);
            }

            return advertisedCapabilities.ToArray();
        }
    }
}
