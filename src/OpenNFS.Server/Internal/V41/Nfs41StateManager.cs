namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Protocol.V41.Sessions;
    using OpenNFS.Server.Internal.State;
    using OpenNFS.Server.State;

    /// <summary>
    /// The NFSv4.1 client, session and locking state model (RFC 8881 Sections 2.10, 8, 9 and 18.33 to 18.51).
    /// Every public transition takes the single state gate, so the manager is safe to call from concurrent
    /// COMPOUNDs; it never calls into the host. Client records, opens with their share reservations, lock owners,
    /// reclaim records and the grace period are shared with other instances through the state store
    /// (<see cref="Nfs41StateStoreBridge"/>, docs/clustering.md).
    /// </summary>
    internal sealed partial class Nfs41StateManager : INfsFileStateParticipant
    {
        internal const uint ExchangeIdArgumentFlagMask =
            (uint)Nfs41Constants.EXCHGID4_FLAG_SUPP_MOVED_REFER
            | (uint)Nfs41Constants.EXCHGID4_FLAG_SUPP_MOVED_MIGR
            | (uint)Nfs41Constants.EXCHGID4_FLAG_BIND_PRINC_STATEID
            | (uint)Nfs41Constants.EXCHGID4_FLAG_MASK_PNFS
            | (uint)Nfs41Constants.EXCHGID4_FLAG_UPD_CONFIRMED_REC_A;

        private const uint MinimumForeRequestSize = 128;
        private const uint MinimumForeResponseSize = 128;
        private const uint MinimumBackRequestSize = 64;
        private const uint MinimumBackResponseSize = 64;

        // Reply-cache bytes reserved per slot when the negotiated ca_maxresponsesize_cached is smaller: the reply the
        // slot always caches (an error reply such as NFS4ERR_REP_TOO_BIG_TO_CACHE) still takes this much.
        private const long MinimumSlotReplyReservation = 512L;

        private readonly object _Gate = new object();
        private readonly Nfs41StateOptions _Options;
        private readonly NfsStateLimits _Limits;
        private long _ReplyCacheReservedBytes;
        private readonly Func<DateTimeOffset> _UtcNow;
        private readonly uint _BootEpoch;
        private const char FileKeySeparator = '\n';

        private readonly Dictionary<ulong, Nfs41ClientRecord> _ClientsById = new Dictionary<ulong, Nfs41ClientRecord>();
        private long _OpenStateRemovalGeneration;
        private readonly Dictionary<string, Nfs41SessionRecord> _Sessions = new Dictionary<string, Nfs41SessionRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Nfs41OpenStateRecord>> _OpensByFile = new Dictionary<string, List<Nfs41OpenStateRecord>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Nfs41LockStateRecord>> _LocksByFile = new Dictionary<string, List<Nfs41LockStateRecord>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _ReclaimableFilesByOwner = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly List<Nfs41HostLockRelease> _PendingHostReleases = new List<Nfs41HostLockRelease>();
        private uint _NextClientCounter;
        private ulong _NextStateCounter;
        private ulong _NextSessionCounter;
        private DateTimeOffset? _GraceEndsUtc;
        private readonly Nfs41StateStoreBridge _Bridge;
        private readonly SemaphoreSlim _FlushGate = new SemaphoreSlim(1, 1);
        private DateTimeOffset _LastStoreRenewScanUtc = DateTimeOffset.MinValue;
        private DateTimeOffset _LastStoreExpirySweepUtc = DateTimeOffset.MinValue;

        internal Nfs41StateManager(Nfs41StateOptions options, NfsStateSettings stateSettings, Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(stateSettings);
            _Options = options;
            _Limits = stateSettings.Limits;
            _UtcNow = utcNow ?? (static () => DateTimeOffset.UtcNow);
            _Bridge = new Nfs41StateStoreBridge(stateSettings, options.LeaseTime);

            // Client IDs, stateids and session IDs start with a random non-zero epoch, so they are unique across instances
            // that share a state store and across restarts (RFC 8881 2.4 and 8.2.2), as NFSv4.0 client IDs are.
            uint epoch = 0U;
            while (epoch == 0U)
            {
                epoch = BinaryPrimitives.ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));
            }

            _BootEpoch = epoch;
            if (options.GracePeriod > TimeSpan.Zero)
            {
                _GraceEndsUtc = _UtcNow() + options.GracePeriod;
            }
        }

        internal Nfs41StateOptions Options => _Options;

        internal uint BootEpoch => _BootEpoch;

        internal Nfs41StateStoreBridge Store => _Bridge;

        internal int ClientCount
        {
            get
            {
                lock (_Gate)
                {
                    return _ClientsById.Count;
                }
            }
        }

        internal int SessionCount
        {
            get
            {
                lock (_Gate)
                {
                    return _Sessions.Count;
                }
            }
        }

        internal NfsStateLimits Limits => _Limits;

        /// <summary>Gets the reply-cache bytes the live sessions have reserved (NfsStateLimits.MaximumSessionReplyCacheBytes).</summary>
        internal long ReplyCacheReservedBytes
        {
            get
            {
                lock (_Gate)
                {
                    return _ReplyCacheReservedBytes;
                }
            }
        }

        /// <summary>Gets the number of open, lock, and delegation stateids held by every client.</summary>
        internal int StateCount
        {
            get
            {
                lock (_Gate)
                {
                    int count = 0;
                    foreach (Nfs41ClientRecord client in _ClientsById.Values)
                    {
                        count += client.States.Count;
                    }

                    return count;
                }
            }
        }

        /// <summary>Gets the number of open-owner and lock-owner records held by every client.</summary>
        internal int OwnerCount
        {
            get
            {
                lock (_Gate)
                {
                    int count = 0;
                    foreach (Nfs41ClientRecord client in _ClientsById.Values)
                    {
                        count += client.OpenOwners.Count + client.LockOwners.Count;
                    }

                    return count;
                }
            }
        }

        /// <summary>Gets the number of files with open or lock state in the per-file indexes.</summary>
        internal int IndexedFileCount
        {
            get
            {
                lock (_Gate)
                {
                    return _OpensByFile.Count + _LocksByFile.Count;
                }
            }
        }

        internal static bool IsAllZero(byte[] value)
        {
            for (int index = 0; index < value.Length; index++)
            {
                if (value[index] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool IsAllOnes(byte[] value)
        {
            for (int index = 0; index < value.Length; index++)
            {
                if (value[index] != 0xFF)
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool IsCurrentStateIdMarker(stateid4? stateId)
        {
            return stateId?.other is not null
                && stateId.other.Length == 12
                && stateId.seqid == 1U
                && IsAllZero(stateId.other);
        }

        internal static bool IsSpecialStateId(stateid4? stateId)
        {
            return stateId?.other is not null
                && stateId.other.Length == 12
                && (IsAllZero(stateId.other) || IsAllOnes(stateId.other));
        }

        internal static stateid4 CreateInvalidStateId()
        {
            return new stateid4 { seqid = uint.MaxValue, other = new byte[12] };
        }

        // ---------------------------------------------------------------- grace and leases

        internal bool IsGracePeriodActive()
        {
            lock (_Gate)
            {
                return IsGraceActiveUnlocked(_UtcNow());
            }
        }

        /// <summary>
        /// Models a server restart for recovery testing: every session and lock is dropped, the owners that
        /// held state become eligible to reclaim it, and a grace period of the given length begins.
        /// </summary>
        internal void SimulateRestart(TimeSpan gracePeriod)
        {
            lock (_Gate)
            {
                _ReclaimableFilesByOwner.Clear();
                foreach (Nfs41ClientRecord client in _ClientsById.Values)
                {
                    if (!client.Confirmed)
                    {
                        continue;
                    }

                    HashSet<string> files = new HashSet<string>(StringComparer.Ordinal);
                    foreach (Nfs41StateRecord state in client.States.Values)
                    {
                        files.Add(state.FileKey);
                    }

                    _ReclaimableFilesByOwner[client.OwnerKey] = files;
                }

                List<Nfs41ClientRecord> clients = new List<Nfs41ClientRecord>(_ClientsById.Values);
                for (int index = 0; index < clients.Count; index++)
                {
                    RemoveClientUnlocked(clients[index], releaseHostLocks: true);
                }

                _GraceEndsUtc = gracePeriod > TimeSpan.Zero ? _UtcNow() + gracePeriod : null;
            }
        }

        /// <summary>
        /// Gets a counter that changes whenever open state is removed (CLOSE, lease expiry, client removal), so the
        /// owner of per-object host references knows when to re-check them.
        /// </summary>
        internal long OpenStateRemovalGeneration
        {
            get
            {
                lock (_Gate)
                {
                    return _OpenStateRemovalGeneration;
                }
            }
        }

        internal bool HasOpenStateForFile(string fileKey)
        {
            lock (_Gate)
            {
                return _OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? opens) && opens.Count > 0;
            }
        }

        /// <summary>
        /// Reports whether open state is held for the file at a source path in any export.
        /// </summary>
        /// <param name="sourcePath">The host source path.</param>
        /// <returns>True when at least one open stateid refers to the file.</returns>
        public bool HoldsStateForSourcePath(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            lock (_Gate)
            {
                foreach (KeyValuePair<string, List<Nfs41OpenStateRecord>> entry in _OpensByFile)
                {
                    if (entry.Value.Count > 0 && NfsStateSourcePaths.KeyNames(entry.Key, FileKeySeparator, sourcePath))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Moves open and lock state of a source path, and of every path below it, to another source path, so stateids
        /// keep naming the object after the server renames it or keeps it after a removal.
        /// </summary>
        /// <param name="fromSourcePath">The source path the state is held under.</param>
        /// <param name="toSourcePath">The source path to hold it under.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A completed task.</returns>
        public Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(fromSourcePath);
            ArgumentException.ThrowIfNullOrEmpty(toSourcePath);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_Gate)
            {
                foreach (KeyValuePair<string, List<Nfs41OpenStateRecord>> entry in new List<KeyValuePair<string, List<Nfs41OpenStateRecord>>>(_OpensByFile))
                {
                    string? movedKey = NfsStateSourcePaths.RebaseKey(entry.Key, FileKeySeparator, fromSourcePath, toSourcePath, normalizeResult: false);
                    if (movedKey is null)
                    {
                        continue;
                    }

                    _OpensByFile.Remove(entry.Key);
                    List<Nfs41OpenStateRecord> moved = GetOrCreate(_OpensByFile, movedKey);
                    for (int index = 0; index < entry.Value.Count; index++)
                    {
                        Nfs41OpenStateRecord open = entry.Value[index];
                        open.FileKey = movedKey;
                        Nfs41ResolvedHandle handle = open.Handle;
                        string? movedPath = NfsStateSourcePaths.Rebase(handle.Target.SourcePath, fromSourcePath, toSourcePath, normalizeResult: false);
                        if (movedPath is not null)
                        {
                            open.Handle = new Nfs41ResolvedHandle(
                                handle.Export,
                                handle.FileHandle,
                                new NfsFileHandleTarget(handle.Target.ExportPath, movedPath, handle.Target.StableIdentity),
                                handle.PathInfo,
                                handle.OpaqueIdentity);
                        }

                        moved.Add(open);
                    }
                }

                foreach (KeyValuePair<string, List<Nfs41LockStateRecord>> entry in new List<KeyValuePair<string, List<Nfs41LockStateRecord>>>(_LocksByFile))
                {
                    string? movedKey = NfsStateSourcePaths.RebaseKey(entry.Key, FileKeySeparator, fromSourcePath, toSourcePath, normalizeResult: false);
                    if (movedKey is null)
                    {
                        continue;
                    }

                    _LocksByFile.Remove(entry.Key);
                    List<Nfs41LockStateRecord> moved = GetOrCreate(_LocksByFile, movedKey);
                    for (int index = 0; index < entry.Value.Count; index++)
                    {
                        entry.Value[index].FileKey = movedKey;
                        moved.Add(entry.Value[index]);
                    }
                }
            }

            return Task.CompletedTask;
        }

        internal IReadOnlyList<Nfs41HostLockRelease> ExpireLeases()
        {
            lock (_Gate)
            {
                ExpireLeasesUnlocked(_UtcNow());
                return DrainHostReleasesUnlocked();
            }
        }

        /// <summary>
        /// Removes every client whose lease ran out (RFC 8881 8.3). Runs on the periodic sweep and at the start of each
        /// new SEQUENCE, so state of an expired client never blocks a conflicting OPEN or LOCK while waiting for the sweep.
        /// Host lock releases are queued for DrainHostReleases.
        /// </summary>
        private void ExpireLeasesUnlocked(DateTimeOffset now)
        {
            List<Nfs41ClientRecord>? expired = null;
            foreach (Nfs41ClientRecord client in _ClientsById.Values)
            {
                if (client.ActiveCompounds > 0)
                {
                    continue;
                }

                DateTimeOffset since = client.Confirmed ? client.LeaseRenewedUtc : client.CreatedUtc;
                if (now - since > _Options.LeaseTime)
                {
                    expired ??= new List<Nfs41ClientRecord>();
                    expired.Add(client);
                }
            }

            if (expired is null)
            {
                return;
            }

            for (int index = 0; index < expired.Count; index++)
            {
                RemoveClientUnlocked(expired[index], releaseHostLocks: true);
            }
        }

        internal IReadOnlyList<Nfs41HostLockRelease> DrainHostReleases()
        {
            lock (_Gate)
            {
                return DrainHostReleasesUnlocked();
            }
        }

        // ---------------------------------------------------------------- EXCHANGE_ID (RFC 8881 18.35)

        internal EXCHANGE_ID4res ExchangeId(EXCHANGE_ID4args arguments, string principal)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            ArgumentNullException.ThrowIfNull(principal);

            client_owner4? owner = arguments.eia_clientowner;
            if (owner?.co_verifier?.Value is null || owner.co_verifier.Value.Length != 8 || owner.co_ownerid is null)
            {
                return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_BADXDR };
            }

            if ((arguments.eia_flags & ~ExchangeIdArgumentFlagMask) != 0U)
            {
                return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_INVAL };
            }

            if (arguments.eia_client_impl_id is not null && arguments.eia_client_impl_id.Length > 1)
            {
                return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_BADXDR };
            }

            state_protect_how4? how = arguments.eia_state_protect?.spa_how;
            if (how is null)
            {
                return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_BADXDR };
            }

            if (how.Value != state_protect_how4.SP4_NONE)
            {
                // SP4_MACH_CRED and SP4_SSV MUST be requested over RPCSEC_GSS with integrity or privacy
                // (RFC 8881 18.35.3); this server accepts only AUTH_NONE and AUTH_SYS on NFSv4.1.
                return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_INVAL };
            }

            bool update = (arguments.eia_flags & (uint)Nfs41Constants.EXCHGID4_FLAG_UPD_CONFIRMED_REC_A) != 0U;
            string ownerKey = Convert.ToHexString(owner.co_ownerid);
            byte[] verifier = owner.co_verifier.Value;

            lock (_Gate)
            {
                DateTimeOffset now = _UtcNow();
                Nfs41ClientRecord? confirmed = null;
                Nfs41ClientRecord? unconfirmed = null;
                foreach (Nfs41ClientRecord candidate in _ClientsById.Values)
                {
                    if (!string.Equals(candidate.OwnerKey, ownerKey, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (candidate.Confirmed)
                    {
                        confirmed = candidate;
                    }
                    else
                    {
                        unconfirmed = candidate;
                    }
                }

                if (update)
                {
                    if (confirmed is null)
                    {
                        return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_NOENT };
                    }

                    if (!confirmed.Verifier.AsSpan().SequenceEqual(verifier))
                    {
                        return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_NOT_SAME };
                    }

                    if (!string.Equals(confirmed.Principal, principal, StringComparison.Ordinal))
                    {
                        return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_PERM };
                    }

                    return CreateExchangeIdResult(confirmed);
                }

                if (confirmed is not null)
                {
                    if (!string.Equals(confirmed.Principal, principal, StringComparison.Ordinal))
                    {
                        bool leaseLive = now - confirmed.LeaseRenewedUtc <= _Options.LeaseTime;
                        if (confirmed.HasState && leaseLive)
                        {
                            return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_CLID_INUSE };
                        }

                        RemoveClientUnlocked(confirmed, releaseHostLocks: true);
                        confirmed = null;
                    }
                    else if (confirmed.Verifier.AsSpan().SequenceEqual(verifier))
                    {
                        return CreateExchangeIdResult(confirmed);
                    }
                }

                if (unconfirmed is not null)
                {
                    RemoveClientUnlocked(unconfirmed, releaseHostLocks: false);
                }

                if (!MakeRoomForClientUnlocked(now))
                {
                    // NfsStateLimits.MaximumClients: every record is confirmed and live. RFC 8881 18.35 lists no
                    // NFS4ERR_RESOURCE or NFS4ERR_NOSPC for EXCHANGE_ID; NFS4ERR_DELAY (15.1.1.3) has the client retry
                    // once leases have run out and records have been reaped.
                    return new EXCHANGE_ID4res { eir_status = nfsstat4.NFS4ERR_DELAY };
                }

                Nfs41ClientRecord created = new Nfs41ClientRecord(
                    AllocateClientIdUnlocked(),
                    (byte[])owner.co_ownerid.Clone(),
                    (byte[])verifier.Clone(),
                    principal,
                    now);
                created.CreateSessionSequence = 0U;
                created.ExchangeFlags = (uint)Nfs41Constants.EXCHGID4_FLAG_USE_NON_PNFS;
                created.MayReclaim = IsGraceActiveUnlocked(now) && _ReclaimableFilesByOwner.ContainsKey(ownerKey);
                _ClientsById[created.ClientId] = created;
                return CreateExchangeIdResult(created);
            }
        }

        // ---------------------------------------------------------------- CREATE_SESSION (RFC 8881 18.36)

        internal CREATE_SESSION4res CreateSession(CREATE_SESSION4args arguments, string principal, string connectionId)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            ArgumentNullException.ThrowIfNull(principal);
            ArgumentNullException.ThrowIfNull(connectionId);

            if (arguments.csa_clientid is null
                || arguments.csa_sequence is null
                || arguments.csa_fore_chan_attrs is null
                || arguments.csa_back_chan_attrs is null)
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_BADXDR };
            }

            lock (_Gate)
            {
                DateTimeOffset now = _UtcNow();

                // RFC 8881 18.35.4: an unconfirmed record not confirmed within a lease period SHOULD be removed.
                // Expire here as well as in the periodic sweep, so the answer does not depend on when the sweep last ran.
                ExpireLeasesUnlocked(now);
                if (!_ClientsById.TryGetValue(arguments.csa_clientid.Value, out Nfs41ClientRecord? client))
                {
                    return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_STALE_CLIENTID };
                }

                uint sequence = arguments.csa_sequence.Value;
                if (sequence == client.CreateSessionSequence)
                {
                    if (client.CachedCreateSession is null)
                    {
                        return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_SEQ_MISORDERED };
                    }

                    return Nfs41ServerCompoundPayloadCodec.ReadPayload(client.CachedCreateSession, CREATE_SESSION4res.ReadFrom);
                }

                if (sequence != unchecked(client.CreateSessionSequence + 1U))
                {
                    return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_SEQ_MISORDERED };
                }

                CREATE_SESSION4res result = CreateSessionUnlocked(arguments, client, principal, connectionId, now);
                client.CreateSessionSequence = sequence;
                client.CachedCreateSession = EncodeCreateSession(result);
                return result;
            }
        }

        // ---------------------------------------------------------------- DESTROY_SESSION, DESTROY_CLIENTID, BIND_CONN_TO_SESSION, BACKCHANNEL_CTL

        internal DESTROY_SESSION4res DestroySession(DESTROY_SESSION4args arguments, string connectionId)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            byte[]? sessionId = arguments.dsa_sessionid?.Value;
            if (sessionId is null || sessionId.Length != Nfs41SessionId.Length)
            {
                return new DESTROY_SESSION4res { dsr_status = nfsstat4.NFS4ERR_BADXDR };
            }

            lock (_Gate)
            {
                if (!_Sessions.TryGetValue(Convert.ToHexString(sessionId), out Nfs41SessionRecord? session))
                {
                    return new DESTROY_SESSION4res { dsr_status = nfsstat4.NFS4ERR_BADSESSION };
                }

                if (!session.ForeConnections.Contains(connectionId) && !session.BackConnections.Contains(connectionId))
                {
                    // RFC 8881 18.37.3: DESTROY_SESSION MUST be invoked on a connection associated with the session.
                    // With SP4_NONE a COMPOUND carrying SEQUENCE for the session binds the connection implicitly.
                    return new DESTROY_SESSION4res { dsr_status = nfsstat4.NFS4ERR_CONN_NOT_BOUND_TO_SESSION };
                }

                RemoveSessionUnlocked(session);
                return new DESTROY_SESSION4res { dsr_status = nfsstat4.NFS4_OK };
            }
        }

        internal DESTROY_CLIENTID4res DestroyClientId(DESTROY_CLIENTID4args arguments, Nfs41SessionRecord? currentSession)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            if (arguments.dca_clientid is null)
            {
                return new DESTROY_CLIENTID4res { dcr_status = nfsstat4.NFS4ERR_BADXDR };
            }

            lock (_Gate)
            {
                if (!_ClientsById.TryGetValue(arguments.dca_clientid.Value, out Nfs41ClientRecord? client))
                {
                    return new DESTROY_CLIENTID4res { dcr_status = nfsstat4.NFS4ERR_STALE_CLIENTID };
                }

                if (currentSession is not null && currentSession.Client.ClientId == client.ClientId)
                {
                    return new DESTROY_CLIENTID4res { dcr_status = nfsstat4.NFS4ERR_CLIENTID_BUSY };
                }

                bool leaseLive = _UtcNow() - client.LeaseRenewedUtc <= _Options.LeaseTime;
                if (client.Sessions.Count > 0 || (client.HasState && leaseLive))
                {
                    return new DESTROY_CLIENTID4res { dcr_status = nfsstat4.NFS4ERR_CLIENTID_BUSY };
                }

                RemoveClientUnlocked(client, releaseHostLocks: true);
                return new DESTROY_CLIENTID4res { dcr_status = nfsstat4.NFS4_OK };
            }
        }

        internal BIND_CONN_TO_SESSION4res BindConnection(BIND_CONN_TO_SESSION4args arguments, string connectionId)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            byte[]? sessionId = arguments.bctsa_sessid?.Value;
            if (sessionId is null || sessionId.Length != Nfs41SessionId.Length || arguments.bctsa_dir is null)
            {
                return new BIND_CONN_TO_SESSION4res { bctsr_status = nfsstat4.NFS4ERR_BADXDR };
            }

            lock (_Gate)
            {
                if (!_Sessions.TryGetValue(Convert.ToHexString(sessionId), out Nfs41SessionRecord? session))
                {
                    return new BIND_CONN_TO_SESSION4res { bctsr_status = nfsstat4.NFS4ERR_BADSESSION };
                }

                bool boundFore = session.ForeConnections.Contains(connectionId);
                bool boundBack = session.BackConnections.Contains(connectionId);
                bool wantFore;
                bool wantBack;
                channel_dir_from_server4 direction;
                switch (arguments.bctsa_dir.Value)
                {
                    case channel_dir_from_client4.CDFC4_FORE:
                        wantFore = true;
                        wantBack = false;
                        direction = channel_dir_from_server4.CDFS4_FORE;
                        break;
                    case channel_dir_from_client4.CDFC4_BACK:
                        wantFore = false;
                        wantBack = true;
                        direction = channel_dir_from_server4.CDFS4_BACK;
                        break;
                    case channel_dir_from_client4.CDFC4_FORE_OR_BOTH:
                    case channel_dir_from_client4.CDFC4_BACK_OR_BOTH:
                        wantFore = true;
                        wantBack = true;
                        direction = channel_dir_from_server4.CDFS4_BOTH;
                        break;
                    default:
                        return new BIND_CONN_TO_SESSION4res { bctsr_status = nfsstat4.NFS4ERR_INVAL };
                }

                // RFC 8881 18.34.3: rebinding an already-associated connection MUST NOT silently drop a channel.
                if ((boundFore && !wantFore) || (boundBack && !wantBack))
                {
                    return new BIND_CONN_TO_SESSION4res { bctsr_status = nfsstat4.NFS4ERR_INVAL };
                }

                if (!boundFore && !boundBack && CountConnectionsUnlocked(session) >= _Limits.MaximumConnectionsPerSession)
                {
                    // NfsStateLimits.MaximumConnectionsPerSession. RFC 8881 18.34 lists no NFS4ERR_RESOURCE or
                    // NFS4ERR_NOSPC; NFS4ERR_DELAY (15.1.1.3) lets the client retry once a bound connection closes.
                    return new BIND_CONN_TO_SESSION4res { bctsr_status = nfsstat4.NFS4ERR_DELAY };
                }

                if (wantFore)
                {
                    session.ForeConnections.Add(connectionId);
                }

                if (wantBack)
                {
                    session.BackConnections.Add(connectionId);
                    session.WantsBackchannel = true;
                }

                return new BIND_CONN_TO_SESSION4res
                {
                    bctsr_status = nfsstat4.NFS4_OK,
                    bctsr_resok4 = new BIND_CONN_TO_SESSION4resok
                    {
                        bctsr_sessid = new sessionid4 { Value = (byte[])session.SessionId.Clone() },
                        bctsr_dir = direction,
                        bctsr_use_conn_in_rdma_mode = false,
                    },
                };
            }
        }

        internal BACKCHANNEL_CTL4res BackchannelControl(BACKCHANNEL_CTL4args arguments, Nfs41SessionRecord session)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            ArgumentNullException.ThrowIfNull(session);
            callback_sec_parms4[] parameters = arguments.bca_sec_parms ?? Array.Empty<callback_sec_parms4>();
            nfsstat4 securityStatus = CheckCallbackSecurity(parameters);
            if (securityStatus != nfsstat4.NFS4_OK)
            {
                return new BACKCHANNEL_CTL4res { bcr_status = securityStatus };
            }

            lock (_Gate)
            {
                session.CallbackProgram = arguments.bca_cb_program;
                session.CallbackSecurity = parameters;

                // RFC 8881 18.33.3: new callback parameters; the backchannel is probed again before it is relied on.
                session.BackchannelState = Nfs41BackchannelState.Unknown;
                return new BACKCHANNEL_CTL4res { bcr_status = nfsstat4.NFS4_OK };
            }
        }

        internal void ConnectionClosed(string connectionId)
        {
            lock (_Gate)
            {
                foreach (Nfs41SessionRecord session in _Sessions.Values)
                {
                    session.ForeConnections.Remove(connectionId);
                    session.BackConnections.Remove(connectionId);
                }
            }
        }

        // ---------------------------------------------------------------- SEQUENCE (RFC 8881 18.46, 2.10.6)

        internal Nfs41SequenceDecision BeginSequence(
            SEQUENCE4args arguments,
            string connectionId,
            string principal,
            int operationCount,
            int requestSize)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            byte[]? sessionId = arguments.sa_sessionid?.Value;
            if (sessionId is null
                || sessionId.Length != Nfs41SessionId.Length
                || arguments.sa_sequenceid is null
                || arguments.sa_slotid is null
                || arguments.sa_highest_slotid is null)
            {
                return SequenceError(nfsstat4.NFS4ERR_BADXDR);
            }

            lock (_Gate)
            {
                if (!_Sessions.TryGetValue(Convert.ToHexString(sessionId), out Nfs41SessionRecord? session))
                {
                    return SequenceError(nfsstat4.NFS4ERR_BADSESSION);
                }

                uint slotId = arguments.sa_slotid.Value;
                if (slotId >= (uint)session.Slots.Length)
                {
                    return SequenceError(nfsstat4.NFS4ERR_BADSLOT);
                }

                if ((uint)operationCount > session.ForeChannel.MaximumOperations)
                {
                    return SequenceError(nfsstat4.NFS4ERR_TOO_MANY_OPS);
                }

                if ((uint)requestSize > session.ForeChannel.MaximumRequestSize)
                {
                    return SequenceError(nfsstat4.NFS4ERR_REQ_TOO_BIG);
                }

                Nfs41ServerSlot slot = session.Slots[slotId];
                uint sequenceId = arguments.sa_sequenceid.Value;
                session.Client.LeaseRenewedUtc = _UtcNow();
                ExpireLeasesUnlocked(_UtcNow());
                Nfs41SequenceDisposition disposition;
                byte[]? cached = null;
                if (sequenceId == slot.SequenceId)
                {
                    if (slot.InProgress)
                    {
                        return SequenceError(nfsstat4.NFS4ERR_DELAY);
                    }

                    if (!slot.HasReply)
                    {
                        // The contrived initial entry of every slot holds NFS4ERR_SEQ_MISORDERED (RFC 8881 18.36.4).
                        return SequenceError(nfsstat4.NFS4ERR_SEQ_MISORDERED);
                    }

                    if (slot.Principal is not null && !string.Equals(slot.Principal, principal, StringComparison.Ordinal))
                    {
                        // RFC 8881 2.10.6.1.3.1: a retry by a different user MUST get NFS4ERR_SEQ_FALSE_RETRY.
                        return SequenceError(nfsstat4.NFS4ERR_SEQ_FALSE_RETRY);
                    }

                    cached = slot.CachedReply;
                    disposition = cached is null ? Nfs41SequenceDisposition.ReplayUncached : Nfs41SequenceDisposition.ReplayCached;
                }
                else if (sequenceId == unchecked(slot.SequenceId + 1U))
                {
                    if (slot.InProgress)
                    {
                        return SequenceError(nfsstat4.NFS4ERR_DELAY);
                    }

                    disposition = Nfs41SequenceDisposition.New;
                    slot.SequenceId = sequenceId;
                    slot.InProgress = true;
                    slot.HasReply = false;
                    slot.CachedReply = null;
                    slot.Principal = principal;
                }
                else
                {
                    return SequenceError(nfsstat4.NFS4ERR_SEQ_MISORDERED);
                }

                // RFC 8881 18.34.3: with SP4_NONE a SEQUENCE implicitly associates the connection with the fore channel.
                // Past NfsStateLimits.MaximumConnectionsPerSession the request is served without binding the connection.
                if (session.ForeConnections.Contains(connectionId)
                    || CountConnectionsUnlocked(session) < _Limits.MaximumConnectionsPerSession)
                {
                    session.ForeConnections.Add(connectionId);
                }
                Nfs41ClientRecord client = session.Client;
                client.LeaseRenewedUtc = _UtcNow();
                if (disposition == Nfs41SequenceDisposition.New)
                {
                    client.ActiveCompounds++;
                    session.ActiveRequests++;
                }

                uint highest = (uint)session.Slots.Length - 1U;
                SEQUENCE4res result = new SEQUENCE4res
                {
                    sr_status = nfsstat4.NFS4_OK,
                    sr_resok4 = new SEQUENCE4resok
                    {
                        sr_sessionid = new sessionid4 { Value = (byte[])session.SessionId.Clone() },
                        sr_sequenceid = new sequenceid4 { Value = sequenceId },
                        sr_slotid = new slotid4 { Value = slotId },
                        sr_highest_slotid = new slotid4 { Value = highest },
                        sr_target_highest_slotid = new slotid4 { Value = highest },
                        sr_status_flags = ComputeStatusFlagsUnlocked(session),
                    },
                };

                return new Nfs41SequenceDecision(disposition, result, session, slotId, arguments.sa_cachethis, cached);
            }
        }

        internal void CompleteSequence(Nfs41SessionRecord session, uint slotId, byte[]? cachedReply)
        {
            ArgumentNullException.ThrowIfNull(session);
            lock (_Gate)
            {
                Nfs41ServerSlot slot = session.Slots[slotId];
                slot.InProgress = false;
                slot.HasReply = true;
                slot.CachedReply = cachedReply;
                Nfs41ClientRecord client = session.Client;
                if (client.ActiveCompounds > 0)
                {
                    client.ActiveCompounds--;
                }

                if (session.ActiveRequests > 0)
                {
                    session.ActiveRequests--;
                }

                // RFC 8881 8.3: once the COMPOUND finishes, the lease runs for a full lease_time from now.
                client.LeaseRenewedUtc = _UtcNow();
            }
        }

        internal bool IsSessionLive(Nfs41SessionRecord session)
        {
            lock (_Gate)
            {
                return _Sessions.ContainsKey(session.Key);
            }
        }

        // ---------------------------------------------------------------- stateid validation (RFC 8881 8.2.3, 8.2.4)

        internal Nfs41StateLookup ResolveStateId(
            Nfs41ClientRecord client,
            stateid4? stateId,
            string? fileKey,
            bool allowSpecial,
            bool openAllowed,
            bool lockAllowed,
            bool delegationAllowed)
        {
            ArgumentNullException.ThrowIfNull(client);
            if (stateId?.other is null || stateId.other.Length != 12)
            {
                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BADXDR);
            }

            if (IsAllZero(stateId.other))
            {
                if (stateId.seqid == 0U && allowSpecial)
                {
                    return new Nfs41StateLookup(nfsstat4.NFS4_OK, null, isSpecial: true, isReadBypass: false);
                }

                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
            }

            if (IsAllOnes(stateId.other))
            {
                if (stateId.seqid == uint.MaxValue && allowSpecial)
                {
                    return new Nfs41StateLookup(nfsstat4.NFS4_OK, null, isSpecial: true, isReadBypass: true);
                }

                return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
            }

            lock (_Gate)
            {
                if (!client.States.TryGetValue(Convert.ToHexString(stateId.other), out Nfs41StateRecord? state))
                {
                    return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (fileKey is not null && !string.Equals(state.FileKey, fileKey, StringComparison.Ordinal))
                {
                    return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                if (state.IsRevoked)
                {
                    return new Nfs41StateLookup(state.RevokedStatus, state, false, false);
                }

                bool kindAllowed = state.Kind switch
                {
                    Nfs41StateKind.Open => openAllowed,
                    Nfs41StateKind.Lock => lockAllowed,
                    _ => delegationAllowed,
                };
                if (!kindAllowed)
                {
                    return Nfs41StateLookup.Failure(nfsstat4.NFS4ERR_BAD_STATEID);
                }

                nfsstat4 sequenceStatus = CheckSequence(stateId.seqid, state.SequenceId);
                if (sequenceStatus != nfsstat4.NFS4_OK)
                {
                    return Nfs41StateLookup.Failure(sequenceStatus);
                }

                return new Nfs41StateLookup(nfsstat4.NFS4_OK, state, false, false);
            }
        }

        internal nfsstat4 TestStateId(Nfs41ClientRecord client, stateid4? stateId)
        {
            if (stateId?.other is null || stateId.other.Length != 12 || IsSpecialStateId(stateId))
            {
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            Nfs41StateLookup lookup = ResolveStateId(client, stateId, null, false, true, true, true);
            return lookup.Status;
        }

        /// <summary>
        /// Checks READ/WRITE/SETATTR(size) access against the stateid and the file's share reservations
        /// (RFC 8881 Sections 8.2.5, 9.7 and 18.22.3).
        /// </summary>
        internal nfsstat4 CheckIo(Nfs41StateLookup lookup, string fileKey, bool write)
        {
            ArgumentNullException.ThrowIfNull(lookup);
            uint needed = write ? (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE : (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
            lock (_Gate)
            {
                if (lookup.State is Nfs41DelegationStateRecord delegation)
                {
                    // RFC 8881 10.2: a delegation stateid may be used for I/O; a read delegation does not allow WRITE.
                    if (write && delegation.DelegationKind != OpenNFS.Server.Delegations.NfsDelegationKind.Write)
                    {
                        return nfsstat4.NFS4ERR_OPENMODE;
                    }

                    if (_OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? otherOpens))
                    {
                        for (int index = 0; index < otherOpens.Count; index++)
                        {
                            if (otherOpens[index].Client.ClientId != delegation.Client.ClientId && (otherOpens[index].ShareDeny & needed) != 0U)
                            {
                                return nfsstat4.NFS4ERR_LOCKED;
                            }
                        }
                    }

                    return nfsstat4.NFS4_OK;
                }

                Nfs41OpenStateRecord? open = lookup.State switch
                {
                    Nfs41OpenStateRecord openState => openState,
                    Nfs41LockStateRecord lockState => lockState.OpenState,
                    _ => null,
                };

                if (open is not null)
                {
                    if ((open.ShareAccess & needed) == 0U)
                    {
                        // A READ with a stateid for a write-only open is allowed (RFC 8881 18.22.3 permits it, as POSIX does not).
                        if (write)
                        {
                            return nfsstat4.NFS4ERR_OPENMODE;
                        }
                    }

                    return nfsstat4.NFS4_OK;
                }

                if (lookup.IsReadBypass && !write)
                {
                    return nfsstat4.NFS4_OK;
                }

                // Anonymous (or bypass for WRITE) stateid: denied by any share reservation that denies the access.
                if (_OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? opens))
                {
                    for (int index = 0; index < opens.Count; index++)
                    {
                        if ((opens[index].ShareDeny & needed) != 0U)
                        {
                            return nfsstat4.NFS4ERR_LOCKED;
                        }
                    }
                }

                return nfsstat4.NFS4_OK;
            }
        }

        // ---------------------------------------------------------------- OPEN, CLOSE, OPEN_DOWNGRADE (RFC 8881 18.16, 18.2, 18.18)

        /// <summary>
        /// Checks the grace-period and RECLAIM_COMPLETE rules for a non-reclaim OPEN or LOCK (RFC 8881 8.4.2, 18.51.3);
        /// reclaims are decided by <see cref="CheckReclaimAsync"/>.
        /// </summary>
        internal nfsstat4 CheckLockingAllowed(Nfs41ClientRecord client)
        {
            ArgumentNullException.ThrowIfNull(client);
            lock (_Gate)
            {
                if (IsGraceActiveUnlocked(_UtcNow()) || !client.ReclaimComplete)
                {
                    return nfsstat4.NFS4ERR_GRACE;
                }

                return nfsstat4.NFS4_OK;
            }
        }

        internal nfsstat4 CheckShareConflict(Nfs41ClientRecord client, byte[] owner, string fileKey, uint access, uint deny)
        {
            lock (_Gate)
            {
                return CheckShareConflictUnlocked(fileKey, access, deny);
            }
        }

        /// <summary>
        /// Checks NfsStateLimits.MaximumOpensPerClient and MaximumOpenOwnersPerClient before OPEN creates a file, so a
        /// refused OPEN leaves nothing behind. CommitOpen checks again under the same lock that allocates the state.
        /// </summary>
        internal nfsstat4 CheckOpenCapacity(Nfs41ClientRecord client, byte[] owner, string fileKey)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(fileKey);
            lock (_Gate)
            {
                return CheckOpenCapacityUnlocked(client, Convert.ToHexString(owner), fileKey);
            }
        }

        internal nfsstat4 CommitOpen(
            Nfs41ClientRecord client,
            byte[] owner,
            Nfs41ResolvedHandle handle,
            uint access,
            uint deny,
            out stateid4? stateId,
            out Nfs41OpenCommit? commit)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(handle);
            stateId = null;
            commit = null;
            string fileKey = handle.FileKey;
            lock (_Gate)
            {
                if (!_ClientsById.ContainsKey(client.ClientId))
                {
                    return nfsstat4.NFS4ERR_EXPIRED;
                }

                nfsstat4 conflict = CheckShareConflictUnlocked(fileKey, access, deny);
                if (conflict != nfsstat4.NFS4_OK)
                {
                    return conflict;
                }

                string ownerKey = Convert.ToHexString(owner);
                nfsstat4 capacity = CheckOpenCapacityUnlocked(client, ownerKey, fileKey);
                if (capacity != nfsstat4.NFS4_OK)
                {
                    return capacity;
                }

                if (!client.OpenOwners.TryGetValue(ownerKey, out Nfs41OpenOwnerRecord? openOwner))
                {
                    openOwner = new Nfs41OpenOwnerRecord(client, (byte[])owner.Clone());
                    client.OpenOwners[ownerKey] = openOwner;
                }

                Nfs41OpenStateRecord? existing = FindOpenUnlocked(fileKey, openOwner);
                if (existing is not null)
                {
                    commit = new Nfs41OpenCommit(existing, false, existing.ShareAccess, existing.ShareDeny, existing.AccessHistory, existing.DenyHistory, existing.SequenceId, existing.Handle);
                    existing.ShareAccess |= access;
                    existing.ShareDeny |= deny;
                    existing.AccessHistory |= 1U << (int)access;
                    existing.DenyHistory |= 1U << (int)deny;
                    existing.Handle = handle;
                    existing.IncrementSequence();
                    stateId = existing.ToStateId();
                    return nfsstat4.NFS4_OK;
                }

                Nfs41OpenStateRecord created = new Nfs41OpenStateRecord(AllocateOtherUnlocked(), openOwner, fileKey, handle)
                {
                    ShareAccess = access,
                    ShareDeny = deny,
                    AccessHistory = 1U << (int)access,
                    DenyHistory = 1U << (int)deny,
                };
                client.States[created.OtherKey] = created;
                GetOrCreate(_OpensByFile, fileKey).Add(created);
                stateId = created.ToStateId();
                commit = new Nfs41OpenCommit(created, true, 0U, 0U, 0U, 0U, created.SequenceId, handle);
                return nfsstat4.NFS4_OK;
            }
        }

        internal nfsstat4 Close(Nfs41OpenStateRecord open, out stateid4? stateId)
        {
            ArgumentNullException.ThrowIfNull(open);
            stateId = null;
            lock (_Gate)
            {
                for (int index = 0; index < open.LockStates.Count; index++)
                {
                    if (open.LockStates[index].Locks.Count > 0)
                    {
                        return nfsstat4.NFS4ERR_LOCKS_HELD;
                    }
                }

                RemoveOpenUnlocked(open, releaseHostLocks: false);
                stateId = CreateInvalidStateId();
                return nfsstat4.NFS4_OK;
            }
        }

        internal nfsstat4 Downgrade(Nfs41OpenStateRecord open, uint access, uint deny, out stateid4? stateId)
        {
            ArgumentNullException.ThrowIfNull(open);
            stateId = null;
            lock (_Gate)
            {
                if ((access & ~open.ShareAccess) != 0U || (deny & ~open.ShareDeny) != 0U)
                {
                    return nfsstat4.NFS4ERR_INVAL;
                }

                if (!IsUnionOfHistory(access, open.AccessHistory, allowEmpty: false)
                    || !IsUnionOfHistory(deny, open.DenyHistory, allowEmpty: false))
                {
                    return nfsstat4.NFS4ERR_INVAL;
                }

                open.ShareAccess = access;
                open.ShareDeny = deny;
                open.AccessHistory = FilterHistory(open.AccessHistory, access);
                open.DenyHistory = FilterHistory(open.DenyHistory, deny);
                open.AccessHistory |= 1U << (int)access;
                open.DenyHistory |= 1U << (int)deny;
                open.IncrementSequence();
                stateId = open.ToStateId();
                if (open.Client.StoreKey is not null)
                {
                    string openKey = _Bridge.CreateOpenKey(open.OtherKey);
                    _Bridge.Enqueue(token => _Bridge.Store.UpdateOpenAsync(openKey, access, deny, token));
                }

                return nfsstat4.NFS4_OK;
            }
        }

        // ---------------------------------------------------------------- LOCK, LOCKT, LOCKU (RFC 8881 18.10 to 18.12)

        internal Nfs41LockOutcome Lock(
            Nfs41ClientRecord client,
            Nfs41OpenStateRecord? openState,
            Nfs41LockStateRecord? lockState,
            byte[]? newLockOwner,
            ulong offset,
            ulong end,
            bool exclusive,
            out Nfs41LockStateRecord? grantedState,
            out List<Nfs41ByteRangeLock>? previousLocks)
        {
            ArgumentNullException.ThrowIfNull(client);
            grantedState = null;
            previousLocks = null;
            lock (_Gate)
            {
                Nfs41OpenStateRecord open = lockState?.OpenState ?? openState
                    ?? throw new ArgumentException("A LOCK requires an open or lock state.", nameof(openState));
                if (open.IsRevoked || !client.States.ContainsKey(open.OtherKey))
                {
                    return new Nfs41LockOutcome(nfsstat4.NFS4ERR_BAD_STATEID, null, null);
                }

                uint needed = exclusive ? (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WRITE : (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
                if ((open.ShareAccess & needed) == 0U)
                {
                    return new Nfs41LockOutcome(nfsstat4.NFS4ERR_OPENMODE, null, null);
                }

                Nfs41LockOwnerRecord? owner;
                string ownerKey;
                if (lockState is not null)
                {
                    owner = lockState.Owner;
                    ownerKey = owner.Key;
                }
                else
                {
                    ownerKey = Convert.ToHexString(newLockOwner!);
                    client.LockOwners.TryGetValue(ownerKey, out owner);
                }

                Nfs41LockConflictInfo? conflict = FindLockConflictUnlocked(open.FileKey, client.ClientId, ownerKey, offset, end, exclusive);
                if (conflict is not null)
                {
                    return new Nfs41LockOutcome(nfsstat4.NFS4ERR_DENIED, null, conflict);
                }

                // NfsStateLimits bounds, checked before anything is allocated. RFC 8881 18.10 lists neither
                // NFS4ERR_RESOURCE nor NFS4ERR_NOSPC for LOCK; NFS4ERR_DELAY (15.1.1.3) is the error it allows for a
                // server that cannot take the request now (NFS4ERR_DENIED would claim a conflicting lock).
                Nfs41LockStateRecord? target = lockState ?? (owner is null ? null : FindLockStateUnlocked(open, owner));
                if (owner is null && client.LockOwners.Count >= _Limits.MaximumLockOwnersPerClient)
                {
                    PruneIdleLockOwnersUnlocked(client);
                    if (client.LockOwners.Count >= _Limits.MaximumLockOwnersPerClient)
                    {
                        return new Nfs41LockOutcome(nfsstat4.NFS4ERR_DELAY, null, null);
                    }
                }

                if (target is null
                    && client.States.Count >= _Limits.MaximumLockOwnersPerClient
                    && CountStatesUnlocked<Nfs41LockStateRecord>(client) >= _Limits.MaximumLockOwnersPerClient)
                {
                    return new Nfs41LockOutcome(nfsstat4.NFS4ERR_DELAY, null, null);
                }

                List<Nfs41ByteRangeLock> projected = target is null ? new List<Nfs41ByteRangeLock>() : new List<Nfs41ByteRangeLock>(target.Locks);
                ApplyLock(projected, offset, end, exclusive);
                if (projected.Count > _Limits.MaximumLockRangesPerOwner)
                {
                    return new Nfs41LockOutcome(nfsstat4.NFS4ERR_DELAY, null, null);
                }

                if (owner is null)
                {
                    owner = new Nfs41LockOwnerRecord(client, (byte[])newLockOwner!.Clone());
                    client.LockOwners[ownerKey] = owner;
                }

                if (target is null)
                {
                    // A new lock stateid starts at seqid 1 (RFC 8881 8.2.2).
                    target = CreateLockStateUnlocked(client, owner, open);
                }
                else
                {
                    target.IncrementSequence();
                }

                previousLocks = new List<Nfs41ByteRangeLock>(target.Locks);
                target.Locks.Clear();
                target.Locks.AddRange(projected);
                grantedState = target;
                EnqueueLockOwnerUpsertUnlocked(target);
                return new Nfs41LockOutcome(nfsstat4.NFS4_OK, target.ToStateId(), null);
            }
        }

        internal void RevertLock(Nfs41LockStateRecord state, List<Nfs41ByteRangeLock> previousLocks)
        {
            lock (_Gate)
            {
                state.Locks.Clear();
                state.Locks.AddRange(previousLocks);
            }
        }

        internal Nfs41LockConflictInfo? TestLock(Nfs41ClientRecord client, string fileKey, byte[] owner, ulong offset, ulong end, bool exclusive)
        {
            lock (_Gate)
            {
                return FindLockConflictUnlocked(fileKey, client.ClientId, Convert.ToHexString(owner), offset, end, exclusive);
            }
        }

        internal Nfs41LockOutcome Unlock(Nfs41LockStateRecord state, ulong offset, ulong end)
        {
            ArgumentNullException.ThrowIfNull(state);
            lock (_Gate)
            {
                RemoveRange(state.Locks, offset, end);
                state.IncrementSequence();
                return new Nfs41LockOutcome(nfsstat4.NFS4_OK, state.ToStateId(), null);
            }
        }

        // ---------------------------------------------------------------- FREE_STATEID, RECLAIM_COMPLETE (RFC 8881 18.38, 18.51)

        internal nfsstat4 FreeStateId(Nfs41ClientRecord client, stateid4? stateId)
        {
            ArgumentNullException.ThrowIfNull(client);
            if (stateId?.other is null || stateId.other.Length != 12 || IsSpecialStateId(stateId))
            {
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            lock (_Gate)
            {
                if (!client.States.TryGetValue(Convert.ToHexString(stateId.other), out Nfs41StateRecord? state))
                {
                    return nfsstat4.NFS4ERR_BAD_STATEID;
                }

                if (!state.IsRevoked)
                {
                    nfsstat4 sequenceStatus = CheckSequence(stateId.seqid, state.SequenceId);
                    if (sequenceStatus != nfsstat4.NFS4_OK)
                    {
                        return sequenceStatus;
                    }

                    if (state is Nfs41LockStateRecord lockState)
                    {
                        if (lockState.Locks.Count > 0)
                        {
                            return nfsstat4.NFS4ERR_LOCKS_HELD;
                        }

                        RemoveLockStateUnlocked(lockState, releaseHostLocks: false);
                        return nfsstat4.NFS4_OK;
                    }

                    return nfsstat4.NFS4ERR_LOCKS_HELD;
                }

                client.States.Remove(state.OtherKey);
                if (state is Nfs41OpenStateRecord revokedOpen)
                {
                    RemoveOpenUnlocked(revokedOpen, releaseHostLocks: false);
                }
                else if (state is Nfs41LockStateRecord revokedLock)
                {
                    RemoveLockStateUnlocked(revokedLock, releaseHostLocks: false);
                }

                bool anyRevoked = false;
                foreach (Nfs41StateRecord remaining in client.States.Values)
                {
                    if (remaining.IsRevoked)
                    {
                        anyRevoked = true;
                        break;
                    }
                }

                if (!anyRevoked)
                {
                    client.RevocationFlags = 0U;
                }

                return nfsstat4.NFS4_OK;
            }
        }

        internal nfsstat4 ReclaimComplete(Nfs41ClientRecord client)
        {
            ArgumentNullException.ThrowIfNull(client);
            lock (_Gate)
            {
                if (client.ReclaimComplete)
                {
                    return nfsstat4.NFS4ERR_COMPLETE_ALREADY;
                }

                client.ReclaimComplete = true;
                if (client.MayReclaim)
                {
                    _ReclaimableFilesByOwner.Remove(client.OwnerKey);
                    if (_ReclaimableFilesByOwner.Count == 0)
                    {
                        // RFC 8881 18.51.4: once every client that could reclaim has finished, grace may end early.
                        _GraceEndsUtc = null;
                    }
                }

                return nfsstat4.NFS4_OK;
            }
        }

        // ---------------------------------------------------------------- shared state store (docs/clustering.md)

        /// <summary>
        /// Refreshes the cached cluster grace period from the state store; called before every grace decision
        /// (OPEN, LOCK, LOCKT, RECLAIM_COMPLETE), so a grace period begun through another instance applies here at once.
        /// </summary>
        internal Task RefreshGraceAsync(CancellationToken cancellationToken)
        {
            return _Bridge.RefreshGraceAsync(cancellationToken);
        }

        /// <summary>
        /// RFC 8881 section 8.4.2: during a grace period READ, WRITE, and SETATTR of size are refused with NFS4ERR_GRACE
        /// unless no state that may still be reclaimed could conflict with them. During this instance's own grace period
        /// the only record of reclaimable state is the set of files each owner held, so I/O on a file another owner may
        /// still reclaim (it has not sent RECLAIM_COMPLETE) is refused. During a cluster grace period the store answers
        /// from its reclaim records (<see cref="INfsStateStore.HasReclaimableConflictAsync"/>). The requesting client's
        /// own records never conflict.
        /// </summary>
        internal async Task<nfsstat4> CheckGraceIoAsync(
            Nfs41ClientRecord client,
            Nfs41ResolvedHandle handle,
            NfsStateIoKind kind,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(handle);
            DateTimeOffset now = _UtcNow();
            string fileKey = handle.FileKey;
            lock (_Gate)
            {
                if (_GraceEndsUtc.HasValue && _GraceEndsUtc.Value > now)
                {
                    foreach (KeyValuePair<string, HashSet<string>> entry in _ReclaimableFilesByOwner)
                    {
                        if (!string.Equals(entry.Key, client.OwnerKey, StringComparison.Ordinal) && entry.Value.Contains(fileKey))
                        {
                            return nfsstat4.NFS4ERR_GRACE;
                        }
                    }
                }
            }

            bool conflict = await _Bridge.Store.HasReclaimableConflictAsync(
                handle.StoreFileKey,
                Nfs41StateStoreBridge.CreateIdentity(client),
                kind,
                offset,
                length,
                now,
                cancellationToken).ConfigureAwait(false);
            return conflict ? nfsstat4.NFS4ERR_GRACE : nfsstat4.NFS4_OK;
        }

        /// <summary>
        /// Decides whether a reclaim (OPEN with CLAIM_PREVIOUS or LOCK with reclaim set) is allowed: outside a grace
        /// period, or after the client's RECLAIM_COMPLETE, it is NFS4ERR_NO_GRACE (RFC 8881 8.4.3 and 18.51.3); during
        /// grace it must match state the client held before the restart, from this instance's own restart record or from
        /// the store's reclaim records, or it is NFS4ERR_RECLAIM_BAD (RFC 8881 8.4.3).
        /// </summary>
        internal async Task<nfsstat4> CheckReclaimAsync(
            Nfs41ClientRecord client,
            bool open,
            byte[] owner,
            Nfs41ResolvedHandle? file,
            uint access,
            uint deny,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(owner);
            string identity;
            lock (_Gate)
            {
                if (!IsGraceActiveUnlocked(_UtcNow()) || client.ReclaimComplete)
                {
                    return nfsstat4.NFS4ERR_NO_GRACE;
                }

                if (file is null)
                {
                    return client.MayReclaim ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_RECLAIM_BAD;
                }

                if (client.MayReclaim
                    && _ReclaimableFilesByOwner.TryGetValue(client.OwnerKey, out HashSet<string>? files)
                    && files.Contains(file.FileKey))
                {
                    return nfsstat4.NFS4_OK;
                }

                identity = Nfs41StateStoreBridge.CreateIdentity(client);
            }

            string ownerKey = Convert.ToHexString(owner);
            bool reclaimable = open
                ? await _Bridge.Store.HasReclaimableOpenAsync(identity, ownerKey, file.StoreFileKey, access, deny, cancellationToken).ConfigureAwait(false)
                : await _Bridge.Store.HasReclaimableLockAsync(identity, ownerKey, file.StoreFileKey, cancellationToken).ConfigureAwait(false);
            return reclaimable ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_RECLAIM_BAD;
        }

        /// <summary>
        /// Records a committed OPEN in the state store, which checks it against the share reservations other instances
        /// hold and records it in one atomic step (TryAddOpenAsync). On a conflict the local OPEN is undone and the
        /// conflict is returned.
        /// </summary>
        internal async Task<NfsStateConflictKind> PublishOpenAsync(Nfs41OpenCommit commit, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commit);
            Nfs41OpenStateRecord record = commit.Record;
            Nfs41ClientRecord client = record.Client;
            DateTimeOffset now = _UtcNow();
            NfsStateOpen open;
            lock (_Gate)
            {
                if (client.StoreKey is null)
                {
                    return NfsStateConflictKind.None;
                }

                open = new NfsStateOpen(
                    _Bridge.CreateOpenKey(record.OtherKey),
                    record.Handle.StoreFileKey,
                    client.StoreKey,
                    record.Owner.Key,
                    _Bridge.InstanceId,
                    record.ShareAccess,
                    record.ShareDeny);
            }

            NfsStateOpenResult result;
            try
            {
                await EnsureClientRegisteredAsync(client, cancellationToken).ConfigureAwait(false);
                result = await _Bridge.Store.TryAddOpenAsync(open, NfsStateConflictScope.OtherInstances, now, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                WithdrawOpen(commit);
                throw;
            }

            if (!result.Succeeded)
            {
                WithdrawOpen(commit);
                return result.ConflictKind;
            }

            lock (_Gate)
            {
                bool stillTracked = _ClientsById.ContainsKey(client.ClientId)
                    && client.States.TryGetValue(record.OtherKey, out Nfs41StateRecord? current)
                    && ReferenceEquals(current, record);
                if (!stillTracked)
                {
                    // A CLOSE or a lease expiry ran while the store was being written: take the open out again.
                    string openKey = open.OpenKey;
                    _Bridge.Enqueue(token => _Bridge.Store.RemoveOpenAsync(openKey, token));
                }
            }

            return NfsStateConflictKind.None;
        }

        /// <summary>
        /// Completes the client's reclaim in the state store (RFC 8881 18.51.3): its reclaim records are discarded, and when
        /// no client has reclaim records left the cluster grace period ends early (RFC 8881 8.4.2, the semantics of
        /// <see cref="NfsClusterGraceCoordinator.CompleteClientReclaimAsync"/> with endGraceWhenAllComplete).
        /// </summary>
        internal async Task CompleteReclaimInStoreAsync(Nfs41ClientRecord client, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(client);
            string identity = Nfs41StateStoreBridge.CreateIdentity(client);
            int remaining = await _Bridge.Store.CompleteReclaimAsync(identity, cancellationToken).ConfigureAwait(false);
            if (remaining != 0)
            {
                return;
            }

            NfsGracePeriod? grace = await _Bridge.Store.GetGracePeriodAsync(cancellationToken).ConfigureAwait(false);
            if (grace is not null && grace.IsActive(_UtcNow()))
            {
                _ = await _Bridge.Store.EndGraceAsync(grace.Generation, cancellationToken).ConfigureAwait(false);
                _Bridge.ClearGrace(grace.Generation);
            }
        }

        /// <summary>
        /// Runs the queued store writes, renews this instance's client leases in the store, and removes clients whose store
        /// lease ended (dropping their local state too, so host locks are released and retained objects let go).
        /// Called after each COMPOUND and by the lease sweep.
        /// </summary>
        internal async Task FlushStoreAsync(CancellationToken cancellationToken)
        {
            await _FlushGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Exception? firstFailure = null;
                while (true)
                {
                    Func<CancellationToken, Task>[] work = _Bridge.DrainWork();
                    if (work.Length == 0)
                    {
                        break;
                    }

                    for (int index = 0; index < work.Length; index++)
                    {
                        try
                        {
                            await work[index](cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            firstFailure ??= exception;
                        }
                    }
                }

                await RenewStoreLeasesAsync(cancellationToken).ConfigureAwait(false);
                await SweepExpiredStoreClientsAsync(cancellationToken).ConfigureAwait(false);
                if (firstFailure is not null)
                {
                    throw new InvalidOperationException("A write to the NFSv4.1 state store failed.", firstFailure);
                }
            }
            finally
            {
                _FlushGate.Release();
            }
        }

        private void WithdrawOpen(Nfs41OpenCommit commit)
        {
            lock (_Gate)
            {
                Nfs41OpenStateRecord record = commit.Record;
                if (!record.Client.States.TryGetValue(record.OtherKey, out Nfs41StateRecord? current) || !ReferenceEquals(current, record))
                {
                    return;
                }

                if (commit.IsNew)
                {
                    RemoveOpenUnlocked(record, releaseHostLocks: false);
                    return;
                }

                record.ShareAccess = commit.PreviousAccess;
                record.ShareDeny = commit.PreviousDeny;
                record.AccessHistory = commit.PreviousAccessHistory;
                record.DenyHistory = commit.PreviousDenyHistory;
                record.RestoreSequence(commit.PreviousSequenceId);
                record.Handle = commit.PreviousHandle;
            }
        }

        private void EnqueueClientRegistrationUnlocked(Nfs41ClientRecord client)
        {
            _Bridge.Enqueue(token => EnsureClientRegisteredAsync(client, token));
        }

        private void EnqueueLockOwnerUpsertUnlocked(Nfs41LockStateRecord lockState)
        {
            Nfs41ClientRecord client = lockState.Client;
            if (client.StoreKey is null)
            {
                return;
            }

            NfsStateLockOwner record = new NfsStateLockOwner(client.StoreKey, lockState.Owner.Key, lockState.OpenState.Handle.StoreFileKey, _Bridge.InstanceId);
            _Bridge.Enqueue(async token =>
            {
                await EnsureClientRegisteredAsync(client, token).ConfigureAwait(false);
                await _Bridge.Store.UpsertLockOwnerAsync(record, token).ConfigureAwait(false);
            });
        }

        private async Task EnsureClientRegisteredAsync(Nfs41ClientRecord client, CancellationToken cancellationToken)
        {
            DateTimeOffset expiresUtc;
            string storeKey;
            lock (_Gate)
            {
                if (client.StoreKey is null
                    || client.StoreExpiresUtc.HasValue
                    || !_ClientsById.TryGetValue(client.ClientId, out Nfs41ClientRecord? current)
                    || !ReferenceEquals(current, client))
                {
                    return;
                }

                storeKey = client.StoreKey;
                expiresUtc = client.LeaseRenewedUtc + _Bridge.LeaseTime + _Bridge.LeaseMargin;
            }

            await WriteClientRecordAsync(client, storeKey, expiresUtc, cancellationToken).ConfigureAwait(false);
        }

        private async Task WriteClientRecordAsync(Nfs41ClientRecord client, string storeKey, DateTimeOffset expiresUtc, CancellationToken cancellationToken)
        {
            await _Bridge.Store.UpsertClientAsync(
                new NfsStateClient(storeKey, Nfs41StateStoreBridge.CreateIdentity(client), _Bridge.InstanceId, Nfs41StateStoreBridge.ProtocolTag, expiresUtc),
                cancellationToken).ConfigureAwait(false);
            lock (_Gate)
            {
                if (!client.StoreExpiresUtc.HasValue || client.StoreExpiresUtc.Value < expiresUtc)
                {
                    client.StoreExpiresUtc = expiresUtc;
                }
            }
        }

        private async Task RenewStoreLeasesAsync(CancellationToken cancellationToken)
        {
            List<Nfs41ClientRecord> renewals = new List<Nfs41ClientRecord>();
            List<DateTimeOffset> expirations = new List<DateTimeOffset>();
            DateTimeOffset now = _UtcNow();
            lock (_Gate)
            {
                if (now - _LastStoreRenewScanUtc < _Bridge.RenewScanInterval && now >= _LastStoreRenewScanUtc)
                {
                    return;
                }

                _LastStoreRenewScanUtc = now;
                TimeSpan lagThreshold = TimeSpan.FromTicks(_Bridge.LeaseMargin.Ticks / 2L);
                foreach (Nfs41ClientRecord client in _ClientsById.Values)
                {
                    if (!client.Confirmed || client.StoreKey is null || !client.StoreExpiresUtc.HasValue)
                    {
                        continue;
                    }

                    DateTimeOffset target = client.LeaseRenewedUtc + _Bridge.LeaseTime + _Bridge.LeaseMargin;
                    if (target - client.StoreExpiresUtc.Value >= lagThreshold)
                    {
                        renewals.Add(client);
                        expirations.Add(target);
                    }
                }
            }

            for (int index = 0; index < renewals.Count; index++)
            {
                await WriteClientRecordAsync(renewals[index], renewals[index].StoreKey!, expirations[index], cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task SweepExpiredStoreClientsAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset now = _UtcNow();
            lock (_Gate)
            {
                if (now - _LastStoreExpirySweepUtc < _Bridge.LeaseTime && now >= _LastStoreExpirySweepUtc)
                {
                    return;
                }

                _LastStoreExpirySweepUtc = now;
            }

            IReadOnlyList<NfsStateClient> removed = await _Bridge.Store.RemoveExpiredClientsAsync(now, cancellationToken).ConfigureAwait(false);
            if (removed.Count == 0)
            {
                return;
            }

            lock (_Gate)
            {
                List<Nfs41ClientRecord> localClients = new List<Nfs41ClientRecord>();
                for (int index = 0; index < removed.Count; index++)
                {
                    if (!string.Equals(removed[index].InstanceId, _Bridge.InstanceId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (Nfs41ClientRecord client in _ClientsById.Values)
                    {
                        if (string.Equals(client.StoreKey, removed[index].ClientKey, StringComparison.Ordinal))
                        {
                            localClients.Add(client);
                        }
                    }
                }

                for (int index = 0; index < localClients.Count; index++)
                {
                    RemoveClientUnlocked(localClients[index], releaseHostLocks: true);
                }
            }
        }

        /// <summary>
        /// Revokes every lock of a client for administrative reasons (RFC 8881 8.5); used by tests and hosts.
        /// </summary>
        internal void RevokeClientState(ulong clientId)
        {
            lock (_Gate)
            {
                if (!_ClientsById.TryGetValue(clientId, out Nfs41ClientRecord? client))
                {
                    return;
                }

                foreach (Nfs41StateRecord state in client.States.Values)
                {
                    state.RevokedStatus = nfsstat4.NFS4ERR_ADMIN_REVOKED;
                    if (state is Nfs41OpenStateRecord open)
                    {
                        DetachOpenFromFileUnlocked(open);
                    }
                    else if (state is Nfs41LockStateRecord lockState)
                    {
                        QueueHostReleasesUnlocked(lockState);
                        lockState.Locks.Clear();
                        DetachLockFromFileUnlocked(lockState);
                    }
                }

                client.RevocationFlags |= (uint)Nfs41Constants.SEQ4_STATUS_ADMIN_STATE_REVOKED;
            }
        }

        internal bool TryGetClient(ulong clientId, out Nfs41ClientRecord? client)
        {
            lock (_Gate)
            {
                return _ClientsById.TryGetValue(clientId, out client);
            }
        }

        // ---------------------------------------------------------------- private helpers

        private static nfsstat4 CheckSequence(uint requested, uint current)
        {
            if (requested == 0U || requested == current)
            {
                return nfsstat4.NFS4_OK;
            }

            return requested > current ? nfsstat4.NFS4ERR_BAD_STATEID : nfsstat4.NFS4ERR_OLD_STATEID;
        }

        private static bool IsUnionOfHistory(uint value, uint history, bool allowEmpty)
        {
            List<uint> values = new List<uint>();
            for (int bit = 0; bit < 4; bit++)
            {
                if ((history & (1U << bit)) != 0U)
                {
                    values.Add((uint)bit);
                }
            }

            int combinations = 1 << values.Count;
            for (int mask = allowEmpty ? 0 : 1; mask < combinations; mask++)
            {
                uint union = 0U;
                for (int index = 0; index < values.Count; index++)
                {
                    if ((mask & (1 << index)) != 0)
                    {
                        union |= values[index];
                    }
                }

                if (union == value)
                {
                    return true;
                }
            }

            return false;
        }

        private static uint FilterHistory(uint history, uint allowed)
        {
            uint result = 0U;
            for (int bit = 0; bit < 4; bit++)
            {
                if ((history & (1U << bit)) != 0U && ((uint)bit & ~allowed) == 0U)
                {
                    result |= 1U << bit;
                }
            }

            return result;
        }

        private static void ApplyLock(List<Nfs41ByteRangeLock> locks, ulong offset, ulong end, bool exclusive)
        {
            RemoveRange(locks, offset, end);
            locks.Add(new Nfs41ByteRangeLock(offset, end, exclusive));
            locks.Sort(static (left, right) => left.Offset.CompareTo(right.Offset));

            // Coalesce adjacent or overlapping ranges of the same type held by the same owner.
            for (int index = locks.Count - 1; index > 0; index--)
            {
                Nfs41ByteRangeLock previous = locks[index - 1];
                Nfs41ByteRangeLock current = locks[index];
                if (previous.Exclusive == current.Exclusive && previous.End >= current.Offset)
                {
                    ulong mergedEnd = Math.Max(previous.End, current.End);
                    locks[index - 1] = new Nfs41ByteRangeLock(previous.Offset, mergedEnd, previous.Exclusive);
                    locks.RemoveAt(index);
                }
            }
        }

        private static void RemoveRange(List<Nfs41ByteRangeLock> locks, ulong offset, ulong end)
        {
            for (int index = locks.Count - 1; index >= 0; index--)
            {
                Nfs41ByteRangeLock existing = locks[index];
                if (!existing.Overlaps(offset, end))
                {
                    continue;
                }

                locks.RemoveAt(index);
                if (existing.Offset < offset)
                {
                    locks.Add(new Nfs41ByteRangeLock(existing.Offset, offset, existing.Exclusive));
                }

                if (existing.End > end)
                {
                    locks.Add(new Nfs41ByteRangeLock(end, existing.End, existing.Exclusive));
                }
            }

            locks.Sort(static (left, right) => left.Offset.CompareTo(right.Offset));
        }

        private static List<T> GetOrCreate<T>(Dictionary<string, List<T>> map, string key)
        {
            if (!map.TryGetValue(key, out List<T>? list))
            {
                list = new List<T>();
                map[key] = list;
            }

            return list;
        }

        private static nfsstat4 CheckCallbackSecurity(callback_sec_parms4[] parameters)
        {
            if (parameters.Length == 0)
            {
                return nfsstat4.NFS4_OK;
            }

            bool gss = false;
            for (int index = 0; index < parameters.Length; index++)
            {
                uint flavor = parameters[index].cb_secflavor;
                if (flavor == 0U || flavor == 1U)
                {
                    return nfsstat4.NFS4_OK;
                }

                gss |= flavor == 6U;
            }

            // RFC 8881 18.33.3 and 18.36.3: RPCSEC_GSS parameters name a gcbp_handle_from_server; this server holds no
            // RPCSEC_GSS contexts, so the handle does not exist, which is NFS4ERR_NOENT. Any other flavor is an invalid
            // argument. NFS4ERR_ENCR_ALG_UNSUPP is defined for EXCHANGE_ID only (15.2).
            return gss ? nfsstat4.NFS4ERR_NOENT : nfsstat4.NFS4ERR_INVAL;
        }

        private static Nfs41SequenceDecision SequenceError(nfsstat4 status)
        {
            return new Nfs41SequenceDecision(
                Nfs41SequenceDisposition.Error,
                new SEQUENCE4res { sr_status = status },
                null,
                0U,
                false,
                null);
        }

        private static byte[] EncodeCreateSession(CREATE_SESSION4res result)
        {
            OpenNFS.Rpc.Xdr.XdrWriter writer = new OpenNFS.Rpc.Xdr.XdrWriter();
            result.WriteTo(writer);
            return writer.ToArray();
        }

        private static channel_attrs4 ToWire(Nfs41ChannelAttributes attributes)
        {
            return new channel_attrs4
            {
                ca_headerpadsize = new count4 { Value = attributes.HeaderPadSize },
                ca_maxrequestsize = new count4 { Value = attributes.MaximumRequestSize },
                ca_maxresponsesize = new count4 { Value = attributes.MaximumResponseSize },
                ca_maxresponsesize_cached = new count4 { Value = attributes.MaximumCachedResponseSize },
                ca_maxoperations = new count4 { Value = attributes.MaximumOperations },
                ca_maxrequests = new count4 { Value = attributes.MaximumRequests },
                ca_rdma_ird = Array.Empty<uint>(),
            };
        }

        private bool IsGraceActiveUnlocked(DateTimeOffset now)
        {
            if (_Bridge.GetActiveGrace(now) is not null)
            {
                // A cluster grace period recorded in the state store (an instance restarted or failed).
                return true;
            }

            if (!_GraceEndsUtc.HasValue)
            {
                return false;
            }

            if (_GraceEndsUtc.Value <= now)
            {
                _GraceEndsUtc = null;
                _ReclaimableFilesByOwner.Clear();
                return false;
            }

            return true;
        }

        private uint ComputeStatusFlagsUnlocked(Nfs41SessionRecord session)
        {
            Nfs41ClientRecord client = session.Client;
            uint flags = client.RevocationFlags;
            // RFC 8881 18.46.3: CB_PATH_DOWN_SESSION when this session's backchannel is unusable (no connection, or the last
            // callback on it failed); CB_PATH_DOWN when no session of the client has a usable one.
            if (session.WantsBackchannel && (session.BackConnections.Count == 0 || session.BackchannelState == Nfs41BackchannelState.Down))
            {
                flags |= (uint)Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN_SESSION;
            }

            bool anyWants = false;
            bool anyBack = false;
            foreach (Nfs41SessionRecord candidate in client.Sessions.Values)
            {
                anyWants |= candidate.WantsBackchannel;
                anyBack |= candidate.BackConnections.Count > 0 && candidate.BackchannelState != Nfs41BackchannelState.Down;
            }

            if (anyWants && !anyBack)
            {
                flags |= (uint)Nfs41Constants.SEQ4_STATUS_CB_PATH_DOWN;
            }

            if (client.MayReclaim && !client.ReclaimComplete && IsGraceActiveUnlocked(_UtcNow()))
            {
                flags |= (uint)Nfs41Constants.SEQ4_STATUS_RESTART_RECLAIM_NEEDED;
            }

            return flags;
        }

        private EXCHANGE_ID4res CreateExchangeIdResult(Nfs41ClientRecord client)
        {
            uint flags = client.ExchangeFlags;
            if (client.Confirmed)
            {
                flags |= (uint)Nfs41Constants.EXCHGID4_FLAG_CONFIRMED_R;
            }

            return new EXCHANGE_ID4res
            {
                eir_status = nfsstat4.NFS4_OK,
                eir_resok4 = new EXCHANGE_ID4resok
                {
                    eir_clientid = new clientid4 { Value = client.ClientId },
                    eir_sequenceid = new sequenceid4 { Value = unchecked(client.CreateSessionSequence + 1U) },
                    eir_flags = flags,
                    eir_state_protect = new state_protect4_r { spr_how = state_protect_how4.SP4_NONE },
                    eir_server_owner = new server_owner4
                    {
                        so_minor_id = _Options.ServerOwnerMinorId,
                        so_major_id = (byte[])_Options.ServerOwnerMajorId.Clone(),
                    },
                    eir_server_scope = (byte[])_Options.ServerScope.Clone(),
                    eir_server_impl_id = new[]
                    {
                        new nfs_impl_id4
                        {
                            nii_domain = new utf8str_cis { Value = new utf8string { Value = Encoding.UTF8.GetBytes(_Options.ImplementationDomain) } },
                            nii_name = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(_Options.ImplementationName) } },
                            nii_date = new nfstime4 { seconds = 0L, nseconds = 0U },
                        },
                    },
                },
            };
        }

        private CREATE_SESSION4res CreateSessionUnlocked(
            CREATE_SESSION4args arguments,
            Nfs41ClientRecord client,
            string principal,
            string connectionId,
            DateTimeOffset now)
        {
            if (!string.Equals(client.Principal, principal, StringComparison.Ordinal))
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_CLID_INUSE };
            }

            channel_attrs4 fore = arguments.csa_fore_chan_attrs!;
            channel_attrs4 back = arguments.csa_back_chan_attrs!;
            if ((fore.ca_rdma_ird?.Length ?? 0) > 1 || (back.ca_rdma_ird?.Length ?? 0) > 1)
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_BADXDR };
            }

            uint knownFlags = (uint)Nfs41Constants.CREATE_SESSION4_FLAG_PERSIST
                | (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN
                | (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_RDMA;
            if ((arguments.csa_flags & ~knownFlags) != 0U)
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_INVAL };
            }

            uint foreRequest = fore.ca_maxrequestsize?.Value ?? 0U;
            uint foreResponse = fore.ca_maxresponsesize?.Value ?? 0U;
            uint foreRequests = fore.ca_maxrequests?.Value ?? 0U;
            uint foreOperations = fore.ca_maxoperations?.Value ?? 0U;
            if (foreRequest < MinimumForeRequestSize || foreResponse < MinimumForeResponseSize || foreRequests == 0U || foreOperations == 0U)
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_TOOSMALL };
            }

            uint backRequest = back.ca_maxrequestsize?.Value ?? 0U;
            uint backResponse = back.ca_maxresponsesize?.Value ?? 0U;
            uint backRequests = back.ca_maxrequests?.Value ?? 0U;
            uint backOperations = back.ca_maxoperations?.Value ?? 0U;
            bool wantBack = (arguments.csa_flags & (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN) != 0U;
            // RFC 8881 18.36.3: values the server cannot accept on either channel are NFS4ERR_TOOSMALL, whether or not
            // the client asks for the backchannel now (it may bind one later with BIND_CONN_TO_SESSION).
            if ((backRequest < MinimumBackRequestSize || backResponse < MinimumBackResponseSize || backRequests == 0U || backOperations == 0U))
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_TOOSMALL };
            }

            callback_sec_parms4[] security = arguments.csa_sec_parms ?? Array.Empty<callback_sec_parms4>();
            nfsstat4 securityStatus = CheckCallbackSecurity(security);
            if (securityStatus != nfsstat4.NFS4_OK)
            {
                return new CREATE_SESSION4res { csr_status = securityStatus };
            }

            if (client.Sessions.Count >= _Limits.MaximumSessionsPerClient)
            {
                // NfsStateLimits.MaximumSessionsPerClient: RFC 8881 18.36.4 phase 4 answers a session the server has no
                // room for with NFS4ERR_NOSPC.
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_NOSPC };
            }

            Nfs41ChannelAttributes serverFore = _Options.ForeChannelMaximums;
            uint negotiatedCached = Math.Min(fore.ca_maxresponsesize_cached?.Value ?? 0U, serverFore.MaximumCachedResponseSize);

            // RFC 8881 18.36.3: the server MAY lower ca_maxrequests. It is lowered to NfsStateLimits.MaximumSlotsPerSession
            // and to what the reply-cache budget (NfsStateLimits.MaximumSessionReplyCacheBytes) still holds; with no room
            // for one slot the reply cache cannot be allocated, which 18.36.4 phase 4 answers with NFS4ERR_NOSPC.
            long perSlot = Math.Max(MinimumSlotReplyReservation, negotiatedCached);
            long available = Math.Max(0L, _Limits.MaximumSessionReplyCacheBytes - _ReplyCacheReservedBytes);
            uint slots = Math.Min(Math.Min(foreRequests, serverFore.MaximumRequests), (uint)_Limits.MaximumSlotsPerSession);
            long affordable = available / perSlot;
            if (affordable < slots)
            {
                slots = (uint)affordable;
            }

            if (slots == 0U)
            {
                return new CREATE_SESSION4res { csr_status = nfsstat4.NFS4ERR_NOSPC };
            }

            Nfs41ChannelAttributes negotiatedFore = new Nfs41ChannelAttributes(
                headerPadSize: 0U,
                maximumRequestSize: Math.Min(foreRequest, serverFore.MaximumRequestSize),
                maximumResponseSize: Math.Min(foreResponse, serverFore.MaximumResponseSize),
                maximumCachedResponseSize: negotiatedCached,
                maximumOperations: Math.Min(foreOperations, serverFore.MaximumOperations),
                maximumRequests: slots);
            Nfs41ChannelAttributes serverBack = _Options.BackChannelMaximums;
            Nfs41ChannelAttributes negotiatedBack = new Nfs41ChannelAttributes(
                headerPadSize: 0U,
                maximumRequestSize: Math.Min(backRequest, serverBack.MaximumRequestSize),
                maximumResponseSize: Math.Min(backResponse, serverBack.MaximumResponseSize),
                maximumCachedResponseSize: Math.Min(back.ca_maxresponsesize_cached?.Value ?? 0U, serverBack.MaximumCachedResponseSize),
                maximumOperations: Math.Max(1U, backOperations),
                maximumRequests: Math.Max(1U, backRequests));

            if (!client.Confirmed)
            {
                // RFC 8881 18.36.4 phase 3: confirming a new incarnation replaces the old confirmed record.
                List<Nfs41ClientRecord> previous = new List<Nfs41ClientRecord>();
                foreach (Nfs41ClientRecord candidate in _ClientsById.Values)
                {
                    if (candidate.Confirmed && string.Equals(candidate.OwnerKey, client.OwnerKey, StringComparison.Ordinal))
                    {
                        previous.Add(candidate);
                    }
                }

                for (int index = 0; index < previous.Count; index++)
                {
                    RemoveClientUnlocked(previous[index], releaseHostLocks: true);
                }

                client.Confirmed = true;
                client.StoreKey = _Bridge.CreateClientKey(client.ClientId);
                EnqueueClientRegistrationUnlocked(client);
            }

            uint resultFlags = wantBack ? (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN : 0U;
            byte[] sessionId = AllocateSessionIdUnlocked();
            Nfs41SessionRecord session = new Nfs41SessionRecord(
                sessionId,
                client,
                negotiatedFore,
                negotiatedBack,
                resultFlags,
                arguments.csa_cb_program,
                security);
            session.ForeConnections.Add(connectionId);
            if (wantBack)
            {
                session.BackConnections.Add(connectionId);
                session.WantsBackchannel = true;
            }

            session.ReplyCacheReservation = perSlot * slots;
            _ReplyCacheReservedBytes += session.ReplyCacheReservation;
            _Sessions[session.Key] = session;
            client.Sessions[session.Key] = session;
            client.LeaseRenewedUtc = now;

            return new CREATE_SESSION4res
            {
                csr_status = nfsstat4.NFS4_OK,
                csr_resok4 = new CREATE_SESSION4resok
                {
                    csr_sessionid = new sessionid4 { Value = (byte[])sessionId.Clone() },
                    csr_sequence = new sequenceid4 { Value = arguments.csa_sequence!.Value },
                    csr_flags = resultFlags,
                    csr_fore_chan_attrs = ToWire(negotiatedFore),
                    csr_back_chan_attrs = ToWire(negotiatedBack),
                },
            };
        }

        private nfsstat4 CheckShareConflictUnlocked(string fileKey, uint access, uint deny)
        {
            if (!_OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? opens))
            {
                return nfsstat4.NFS4_OK;
            }

            for (int index = 0; index < opens.Count; index++)
            {
                Nfs41OpenStateRecord existing = opens[index];
                if ((access & existing.ShareDeny) != 0U || (deny & existing.ShareAccess) != 0U)
                {
                    return nfsstat4.NFS4ERR_SHARE_DENIED;
                }
            }

            return nfsstat4.NFS4_OK;
        }

        private Nfs41OpenStateRecord? FindOpenUnlocked(string fileKey, Nfs41OpenOwnerRecord owner)
        {
            if (!_OpensByFile.TryGetValue(fileKey, out List<Nfs41OpenStateRecord>? opens))
            {
                return null;
            }

            for (int index = 0; index < opens.Count; index++)
            {
                if (ReferenceEquals(opens[index].Owner, owner))
                {
                    return opens[index];
                }
            }

            return null;
        }

        private Nfs41LockStateRecord? FindLockStateUnlocked(Nfs41OpenStateRecord open, Nfs41LockOwnerRecord owner)
        {
            for (int index = 0; index < open.LockStates.Count; index++)
            {
                if (ReferenceEquals(open.LockStates[index].Owner, owner))
                {
                    return open.LockStates[index];
                }
            }

            return null;
        }

        private Nfs41LockStateRecord CreateLockStateUnlocked(Nfs41ClientRecord client, Nfs41LockOwnerRecord owner, Nfs41OpenStateRecord open)
        {
            Nfs41LockStateRecord created = new Nfs41LockStateRecord(AllocateOtherUnlocked(), owner, open);
            open.LockStates.Add(created);
            client.States[created.OtherKey] = created;
            GetOrCreate(_LocksByFile, open.FileKey).Add(created);
            return created;
        }

        private Nfs41LockConflictInfo? FindLockConflictUnlocked(string fileKey, ulong clientId, string ownerKey, ulong offset, ulong end, bool exclusive)
        {
            if (!_LocksByFile.TryGetValue(fileKey, out List<Nfs41LockStateRecord>? states))
            {
                return null;
            }

            for (int stateIndex = 0; stateIndex < states.Count; stateIndex++)
            {
                Nfs41LockStateRecord state = states[stateIndex];
                if (state.Owner.Client.ClientId == clientId && string.Equals(state.Owner.Key, ownerKey, StringComparison.Ordinal))
                {
                    continue;
                }

                for (int lockIndex = 0; lockIndex < state.Locks.Count; lockIndex++)
                {
                    Nfs41ByteRangeLock existing = state.Locks[lockIndex];
                    if (existing.Overlaps(offset, end) && (exclusive || existing.Exclusive))
                    {
                        return new Nfs41LockConflictInfo(
                            state.Owner.Client.ClientId,
                            (byte[])state.Owner.Owner.Clone(),
                            existing.Offset,
                            existing.Length,
                            existing.Exclusive);
                    }
                }
            }

            return null;
        }

        private void RemoveClientUnlocked(Nfs41ClientRecord client, bool releaseHostLocks)
        {
            List<Nfs41SessionRecord> sessions = new List<Nfs41SessionRecord>(client.Sessions.Values);
            for (int index = 0; index < sessions.Count; index++)
            {
                RemoveSessionUnlocked(sessions[index]);
            }

            List<Nfs41StateRecord> states = new List<Nfs41StateRecord>(client.States.Values);
            for (int index = 0; index < states.Count; index++)
            {
                if (states[index] is Nfs41OpenStateRecord open)
                {
                    RemoveOpenUnlocked(open, releaseHostLocks);
                }
                else if (states[index] is Nfs41DelegationStateRecord delegation)
                {
                    DetachDelegationUnlocked(delegation);
                }
            }

            client.States.Clear();
            _ClientsById.Remove(client.ClientId);
            string? storeKey = client.StoreKey;
            if (storeKey is not null)
            {
                _Bridge.Enqueue(token => _Bridge.Store.RemoveClientAsync(storeKey, token));
            }
        }

        private void RemoveSessionUnlocked(Nfs41SessionRecord session)
        {
            if (_Sessions.Remove(session.Key))
            {
                _ReplyCacheReservedBytes -= session.ReplyCacheReservation;
                session.ReplyCacheReservation = 0L;
            }

            session.Client.Sessions.Remove(session.Key);

            // The slot table holds the cached replies (RFC 8881 2.10.6.1); drop them with the session.
            for (int index = 0; index < session.Slots.Length; index++)
            {
                session.Slots[index].CachedReply = null;
            }

            session.ForeConnections.Clear();
            session.BackConnections.Clear();
        }

        private static int CountConnectionsUnlocked(Nfs41SessionRecord session)
        {
            int count = session.ForeConnections.Count;
            foreach (string connection in session.BackConnections)
            {
                if (!session.ForeConnections.Contains(connection))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Keeps the client table within NfsStateLimits.MaximumClients: expired clients are reaped first, then the oldest
        /// unconfirmed record (which holds no state) gives way. Returns false when every record is confirmed and live.
        /// </summary>
        private bool MakeRoomForClientUnlocked(DateTimeOffset now)
        {
            if (_ClientsById.Count < _Limits.MaximumClients)
            {
                return true;
            }

            ExpireLeasesUnlocked(now);
            while (_ClientsById.Count >= _Limits.MaximumClients)
            {
                Nfs41ClientRecord? oldest = null;
                foreach (Nfs41ClientRecord candidate in _ClientsById.Values)
                {
                    if (!candidate.Confirmed
                        && candidate.ActiveCompounds == 0
                        && (oldest is null || candidate.CreatedUtc < oldest.CreatedUtc))
                    {
                        oldest = candidate;
                    }
                }

                if (oldest is null)
                {
                    return false;
                }

                RemoveClientUnlocked(oldest, releaseHostLocks: false);
            }

            return true;
        }

        private static int CountStatesUnlocked<T>(Nfs41ClientRecord client)
            where T : Nfs41StateRecord
        {
            int count = 0;
            foreach (Nfs41StateRecord state in client.States.Values)
            {
                if (state is T)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// NfsStateLimits.MaximumOpensPerClient and MaximumOpenOwnersPerClient for an OPEN by the given owner on the given
        /// file. An NFSv4.1 open-owner has no sequence state of its own (RFC 8881 8.13), so open-owners with no open
        /// stateid are released to make room.
        /// </summary>
        private nfsstat4 CheckOpenCapacityUnlocked(Nfs41ClientRecord client, string ownerKey, string fileKey)
        {
            Nfs41OpenOwnerRecord? owner;
            if (client.OpenOwners.TryGetValue(ownerKey, out owner) && FindOpenUnlocked(fileKey, owner) is not null)
            {
                // An upgrade of an open stateid the client already holds allocates nothing.
                return nfsstat4.NFS4_OK;
            }

            if (client.States.Count >= _Limits.MaximumOpensPerClient
                && CountStatesUnlocked<Nfs41OpenStateRecord>(client) >= _Limits.MaximumOpensPerClient)
            {
                // RFC 8881 18.16 lists NFS4ERR_NOSPC for OPEN (and no NFS4ERR_RESOURCE): the server has no room for the state.
                return nfsstat4.NFS4ERR_NOSPC;
            }

            if (owner is null && client.OpenOwners.Count >= _Limits.MaximumOpenOwnersPerClient)
            {
                PruneIdleOpenOwnersUnlocked(client);
                if (client.OpenOwners.Count >= _Limits.MaximumOpenOwnersPerClient)
                {
                    return nfsstat4.NFS4ERR_NOSPC;
                }
            }

            return nfsstat4.NFS4_OK;
        }

        private static void PruneIdleOpenOwnersUnlocked(Nfs41ClientRecord client)
        {
            HashSet<string> inUse = new HashSet<string>(StringComparer.Ordinal);
            foreach (Nfs41StateRecord state in client.States.Values)
            {
                if (state is Nfs41OpenStateRecord open)
                {
                    inUse.Add(Convert.ToHexString(open.Owner.Owner));
                }
            }

            List<string> idle = new List<string>();
            foreach (string key in client.OpenOwners.Keys)
            {
                if (!inUse.Contains(key))
                {
                    idle.Add(key);
                }
            }

            for (int index = 0; index < idle.Count; index++)
            {
                client.OpenOwners.Remove(idle[index]);
            }
        }

        private static void PruneIdleLockOwnersUnlocked(Nfs41ClientRecord client)
        {
            HashSet<string> inUse = new HashSet<string>(StringComparer.Ordinal);
            foreach (Nfs41StateRecord state in client.States.Values)
            {
                if (state is Nfs41LockStateRecord lockState)
                {
                    inUse.Add(lockState.Owner.Key);
                }
            }

            List<string> idle = new List<string>();
            foreach (string key in client.LockOwners.Keys)
            {
                if (!inUse.Contains(key))
                {
                    idle.Add(key);
                }
            }

            for (int index = 0; index < idle.Count; index++)
            {
                client.LockOwners.Remove(idle[index]);
            }
        }

        private void RemoveOpenUnlocked(Nfs41OpenStateRecord open, bool releaseHostLocks)
        {
            List<Nfs41LockStateRecord> lockStates = new List<Nfs41LockStateRecord>(open.LockStates);
            for (int index = 0; index < lockStates.Count; index++)
            {
                RemoveLockStateUnlocked(lockStates[index], releaseHostLocks);
            }

            open.LockStates.Clear();
            open.Client.States.Remove(open.OtherKey);
            DetachOpenFromFileUnlocked(open);
        }

        private void DetachOpenFromFileUnlocked(Nfs41OpenStateRecord open)
        {
            _OpenStateRemovalGeneration++;
            if (open.Client.StoreKey is not null)
            {
                string openKey = _Bridge.CreateOpenKey(open.OtherKey);
                _Bridge.Enqueue(token => _Bridge.Store.RemoveOpenAsync(openKey, token));
            }

            if (_OpensByFile.TryGetValue(open.FileKey, out List<Nfs41OpenStateRecord>? opens))
            {
                opens.Remove(open);
                if (opens.Count == 0)
                {
                    _OpensByFile.Remove(open.FileKey);
                }
            }
        }

        private void RemoveLockStateUnlocked(Nfs41LockStateRecord lockState, bool releaseHostLocks)
        {
            if (releaseHostLocks)
            {
                QueueHostReleasesUnlocked(lockState);
            }

            lockState.Locks.Clear();
            lockState.OpenState.LockStates.Remove(lockState);
            lockState.Client.States.Remove(lockState.OtherKey);
            DetachLockFromFileUnlocked(lockState);
        }

        private void DetachLockFromFileUnlocked(Nfs41LockStateRecord lockState)
        {
            string? clientKey = lockState.Client.StoreKey;
            if (clientKey is not null)
            {
                NfsStateLockOwner record = new NfsStateLockOwner(clientKey, lockState.Owner.Key, lockState.OpenState.Handle.StoreFileKey, _Bridge.InstanceId);
                _Bridge.Enqueue(token => _Bridge.Store.RemoveLockOwnerAsync(record, token));
            }

            if (_LocksByFile.TryGetValue(lockState.FileKey, out List<Nfs41LockStateRecord>? states))
            {
                states.Remove(lockState);
                if (states.Count == 0)
                {
                    _LocksByFile.Remove(lockState.FileKey);
                }
            }
        }

        private void QueueHostReleasesUnlocked(Nfs41LockStateRecord lockState)
        {
            for (int index = 0; index < lockState.Locks.Count; index++)
            {
                Nfs41ByteRangeLock range = lockState.Locks[index];
                _PendingHostReleases.Add(new Nfs41HostLockRelease(
                    lockState.OpenState.Handle.Target,
                    lockState.Client.ClientId,
                    (byte[])lockState.Owner.Owner.Clone(),
                    range.Offset,
                    range.Length,
                    range.Exclusive));
            }
        }

        private IReadOnlyList<Nfs41HostLockRelease> DrainHostReleasesUnlocked()
        {
            if (_PendingHostReleases.Count == 0)
            {
                return Array.Empty<Nfs41HostLockRelease>();
            }

            Nfs41HostLockRelease[] drained = _PendingHostReleases.ToArray();
            _PendingHostReleases.Clear();
            return drained;
        }

        private ulong AllocateClientIdUnlocked()
        {
            _NextClientCounter++;
            return ((ulong)_BootEpoch << 32) | _NextClientCounter;
        }

        private byte[] AllocateOtherUnlocked()
        {
            _NextStateCounter++;
            byte[] other = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(other.AsSpan(0, 4), _BootEpoch);
            BinaryPrimitives.WriteUInt64BigEndian(other.AsSpan(4, 8), _NextStateCounter);
            return other;
        }

        private byte[] AllocateSessionIdUnlocked()
        {
            _NextSessionCounter++;
            byte[] sessionId = new byte[Nfs41SessionId.Length];
            BinaryPrimitives.WriteUInt32BigEndian(sessionId.AsSpan(0, 4), _BootEpoch);
            BinaryPrimitives.WriteUInt64BigEndian(sessionId.AsSpan(4, 8), _NextSessionCounter);
            RandomNumberGenerator.Fill(sessionId.AsSpan(12, 4));
            return sessionId;
        }
    }
}
