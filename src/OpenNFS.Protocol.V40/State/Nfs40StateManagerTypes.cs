namespace OpenNFS.Protocol.V40.State
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;

    internal sealed class Nfs40ClientRegistrationResult
    {
        internal Nfs40ClientRegistrationResult(
            nfsstat4 status,
            ulong clientId = 0UL,
            byte[]? confirmationVerifier = null,
            string? clientUsingNetId = null,
            string? clientUsingAddress = null)
        {
            Status = status;
            ClientUsingNetId = clientUsingNetId ?? string.Empty;
            ClientUsingAddress = clientUsingAddress ?? string.Empty;
            ClientId = clientId;
            ConfirmationVerifier = confirmationVerifier is null
                ? Array.Empty<byte>()
                : confirmationVerifier.AsSpan().ToArray();
        }

        internal ulong ClientId { get; }

        internal string ClientUsingAddress { get; }

        internal string ClientUsingNetId { get; }

        internal byte[] ConfirmationVerifier { get; }

        internal nfsstat4 Status { get; }
    }

    internal sealed class Nfs40OpenStateTransitionResult
    {
        internal Nfs40OpenStateTransitionResult(
            nfsstat4 status,
            stateid4? stateId = null,
            bool requiresConfirmation = false,
            IReadOnlyList<Nfs40DelegationRecallInfo>? recallRequests = null)
        {
            Status = status;
            StateId = stateId;
            RequiresConfirmation = requiresConfirmation;
            RecallRequests = recallRequests ?? Array.Empty<Nfs40DelegationRecallInfo>();
        }

        internal IReadOnlyList<Nfs40DelegationRecallInfo> RecallRequests { get; }

        internal bool RequiresConfirmation { get; }

        internal stateid4? StateId { get; }

        internal nfsstat4 Status { get; }
    }

    internal sealed class Nfs40DelegationTransitionResult
    {
        internal Nfs40DelegationTransitionResult(nfsstat4 status, Nfs40DelegationState? delegationState = null)
        {
            Status = status;
            DelegationState = delegationState;
        }

        internal Nfs40DelegationState? DelegationState { get; }

        internal nfsstat4 Status { get; }
    }

    internal sealed class Nfs40DelegationRecallInfo
    {
        internal Nfs40DelegationRecallInfo(DelegationStateRecord delegation)
        {
            FileKey = delegation.FileKey;
            ClientId = delegation.Client.ClientId;
            DelegationKind = delegation.Kind;
            StateId = delegation.CreateStateId();
            TokenKey = delegation.TokenKey;
            FileHandle = Nfs40StateManager.CloneBytes(delegation.FileHandle);
            ExportPath = delegation.ExportPath;
            SourcePath = delegation.SourcePath;
        }

        internal ulong ClientId { get; }

        internal NfsDelegationKind DelegationKind { get; }

        internal string FileKey { get; }

        internal stateid4 StateId { get; }

        internal string TokenKey { get; }

        internal byte[] FileHandle { get; }

        internal string ExportPath { get; }

        internal string SourcePath { get; }
    }

    internal sealed class Nfs40DelegationState
    {
        internal Nfs40DelegationState(
            stateid4 stateId,
            NfsDelegationKind delegationKind,
            bool recallRequested,
            string fileKey,
            ulong clientId)
        {
            StateId = stateId;
            DelegationKind = delegationKind;
            RecallRequested = recallRequested;
            FileKey = fileKey;
            ClientId = clientId;
        }

        internal ulong ClientId { get; }

        internal NfsDelegationKind DelegationKind { get; }

        internal string FileKey { get; }

        internal bool RecallRequested { get; }

        internal stateid4 StateId { get; }
    }

    internal sealed class Nfs40LockPreparationResult
    {
        internal Nfs40LockPreparationResult(
            nfsstat4 status,
            Nfs40PendingLockOperation? pendingOperation = null)
        {
            Status = status;
            PendingOperation = pendingOperation;
        }

        internal Nfs40PendingLockOperation? PendingOperation { get; }

        internal nfsstat4 Status { get; }
    }

    internal sealed class Nfs40LockTransitionResult
    {
        internal Nfs40LockTransitionResult(nfsstat4 status, stateid4? stateId = null)
        {
            Status = status;
            StateId = stateId;
        }

        internal stateid4? StateId { get; }

        internal nfsstat4 Status { get; }
    }

    internal sealed class Nfs40ExpiredLockCleanup
    {
        internal Nfs40ExpiredLockCleanup(
            NfsFileHandleTarget target,
            ulong clientId,
            byte[] ownerBytes,
            ulong offset,
            ulong length,
            bool exclusive)
        {
            Target = new NfsFileHandleTarget(target.ExportPath, target.SourcePath, target.StableIdentity);
            ClientId = clientId;
            OwnerBytes = Nfs40StateManager.CloneBytes(ownerBytes);
            Offset = offset;
            Length = length;
            Exclusive = exclusive;
        }

        internal ulong ClientId { get; }

        internal bool Exclusive { get; }

        internal ulong Length { get; }

        internal ulong Offset { get; }

        internal byte[] OwnerBytes { get; }

        internal NfsFileHandleTarget Target { get; }
    }

    internal sealed class Nfs40PendingLockOperation
    {
        internal Nfs40PendingLockOperation(
            ClientRecord client,
            OpenStateRecord openState,
            string fileKey,
            byte[] ownerBytes,
            string ownerKey,
            LockOwnerRecord? existingLockOwner,
            LockStateRecord? existingLockState,
            bool consumesOpenSequenceId)
        {
            Client = client;
            OpenState = openState;
            FileKey = fileKey;
            OwnerBytes = Nfs40StateManager.CloneBytes(ownerBytes);
            OwnerKey = ownerKey;
            ExistingLockOwner = existingLockOwner;
            ExistingLockState = existingLockState;
            ConsumesOpenSequenceId = consumesOpenSequenceId;
            ClientId = client.ClientId;
        }

        internal ClientRecord Client { get; }

        internal ulong ClientId { get; }

        internal uint InitialLockSequenceId { get; init; } = 1U;

        internal bool ConsumesOpenSequenceId { get; }

        internal LockOwnerRecord? ExistingLockOwner { get; }

        internal LockStateRecord? ExistingLockState { get; }

        internal string FileKey { get; }

        internal bool Exclusive { get; set; }

        internal ulong Length { get; set; }

        internal OpenStateRecord OpenState { get; }

        internal ulong Offset { get; set; }

        internal byte[] OwnerBytes { get; }

        internal string OwnerKey { get; }

        internal NfsFileHandleTarget? Target { get; set; }
    }

    internal sealed class ClientRecord
    {
        internal ClientRecord(ulong clientId, string identityKey, byte[] identityBytes, DateTimeOffset lastRenewUtc)
        {
            ClientId = clientId;
            IdentityKey = identityKey;
            IdentityBytes = Nfs40StateManager.CloneBytes(identityBytes);
            DelegationStateKeys = new HashSet<string>(StringComparer.Ordinal);
            LockOwners = new Dictionary<string, LockOwnerRecord>(StringComparer.Ordinal);
            OpenOwners = new Dictionary<string, OpenOwnerRecord>(StringComparer.Ordinal);
            LockStateKeys = new HashSet<string>(StringComparer.Ordinal);
            StateKeys = new HashSet<string>(StringComparer.Ordinal);
            LastRenewUtc = lastRenewUtc;
        }

        internal uint CallbackIdent { get; set; }

        /// <summary>Gets or sets the callback path state the delegation service last observed.</summary>
        internal Nfs40CallbackState CallbackState { get; set; }

        /// <summary>Gets or sets a counter that changes whenever the callback program or address changes.</summary>
        internal long CallbackEpoch { get; set; }

        /// <summary>Gets or sets the AUTH_SYS credential of the SETCLIENTID that set the callback, or null for AUTH_NONE.</summary>
        internal NfsAuthSysCredential? CallbackCredential { get; set; }

        /// <summary>Gets or sets a value indicating whether SETCLIENTID used RPCSEC_GSS, which callbacks cannot use here.</summary>
        internal bool CallbackRequiresGss { get; set; }

        /// <summary>Gets or sets when RENEW last answered NFS4ERR_CB_PATH_DOWN (RFC 7530 Section 10.4.6).</summary>
        internal DateTimeOffset? RenewedWithPathDownUtc { get; set; }

        internal string CallbackAddress { get; set; } = string.Empty;

        internal string CallbackNetId { get; set; } = string.Empty;

        internal uint CallbackProgram { get; set; }

        internal ulong ClientId { get; }

        internal byte[] ClientVerifier { get; set; } = Array.Empty<byte>();

        internal byte[]? CurrentConfirmVerifier { get; set; }

        internal HashSet<string> DelegationStateKeys { get; }

        internal bool HasState => StateKeys.Count > 0 || LockStateKeys.Count > 0 || DelegationStateKeys.Count > 0;

        internal string IdentityKey { get; }

        internal byte[] IdentityBytes { get; }

        internal bool IsConfirmed { get; set; }

        internal DateTimeOffset LastRenewUtc { get; set; }

        internal Nfs40PendingCallbackUpdate? PendingCallbackUpdate { get; set; }

        internal string Principal { get; set; } = string.Empty;

        internal HashSet<string> LockStateKeys { get; }

        internal Dictionary<string, LockOwnerRecord> LockOwners { get; }

        internal Dictionary<string, OpenOwnerRecord> OpenOwners { get; }

        internal HashSet<string> StateKeys { get; }

        internal string StoreKey { get; set; } = string.Empty;

        internal DateTimeOffset? StoreExpiresUtc { get; set; }
    }

    internal sealed class LockOwnerRecord
    {
        internal LockOwnerRecord(ClientRecord client, string ownerKey, byte[] ownerBytes)
        {
            Client = client;
            OwnerKey = ownerKey;
            OwnerBytes = Nfs40StateManager.CloneBytes(ownerBytes);
            StateKeys = new HashSet<string>(StringComparer.Ordinal);
        }

        internal ClientRecord Client { get; }

        internal Nfs40SeqidReplayEntry? LastReply { get; set; }

        internal uint NextExpectedSequenceId { get; set; } = 1U;

        internal byte[] OwnerBytes { get; }

        internal string OwnerKey { get; }

        internal HashSet<string> StateKeys { get; }
    }

    internal sealed class OpenOwnerRecord
    {
        internal OpenOwnerRecord(
            ClientRecord client,
            string ownerKey,
            byte[] ownerBytes,
            uint initialNextExpectedSequenceId = 1U)
        {
            Client = client;
            OwnerKey = ownerKey;
            OwnerBytes = Nfs40StateManager.CloneBytes(ownerBytes);
            NextExpectedSequenceId = initialNextExpectedSequenceId;
        }

        internal ClientRecord Client { get; }

        internal Nfs40SeqidReplayEntry? LastReply { get; set; }

        internal uint NextExpectedSequenceId { get; set; }

        internal byte[] OwnerBytes { get; }

        internal string OwnerKey { get; }

        /// <summary>
        /// Gets or sets the number of open stateids this open-owner holds.
        /// </summary>
        internal int OpenStateCount { get; set; }

        /// <summary>
        /// Gets or sets when the open-owner last opened or closed a file; an owner with no open stateid may be released
        /// once this is a lease period old (RFC 7530 Section 9.1.10).
        /// </summary>
        internal DateTimeOffset LastUsedUtc { get; set; }
    }

    /// <summary>
    /// What an open was before an upgrade, to go back to when the state store refuses it.
    /// </summary>
    internal sealed record OpenUpgrade(uint ShareAccess, uint ShareDeny, uint OpenModes);

    internal sealed class OpenStateRecord
    {
        internal OpenStateRecord(
            byte[] token,
            string fileKey,
            OpenOwnerRecord owner,
            uint shareAccess,
            uint shareDeny,
            bool requiresConfirmation)
        {
            Token = Nfs40StateManager.CloneBytes(token);
            TokenKey = Convert.ToHexString(token);
            FileKey = fileKey;
            Owner = owner;
            ShareAccess = shareAccess;
            ShareDeny = shareDeny;
            OpenModes = Nfs40StateManager.CreateOpenModeBit(shareAccess, shareDeny);
            RequiresConfirmation = requiresConfirmation;
            DelegationStateKeys = new HashSet<string>(StringComparer.Ordinal);
            LockStateKeys = new HashSet<string>(StringComparer.Ordinal);
        }

        internal HashSet<string> DelegationStateKeys { get; }

        internal string FileKey { get; set; }

        internal HashSet<string> LockStateKeys { get; }

        /// <summary>
        /// The share_access and share_deny pairs of the OPENs in effect on this open, one bit per pair (RFC 7530 16.19.4).
        /// </summary>
        internal uint OpenModes { get; set; }

        internal OpenOwnerRecord Owner { get; }

        internal bool RequiresConfirmation { get; set; }

        internal uint ShareAccess { get; set; }

        internal uint ShareDeny { get; set; }

        internal uint StateSequenceId { get; set; } = 1U;

        internal byte[] Token { get; }

        internal string TokenKey { get; }

        internal stateid4 CreateStateId()
        {
            return Nfs40StateManager.CreateStateId(StateSequenceId, Token);
        }
    }

    internal sealed class DelegationStateRecord
    {
        internal DelegationStateRecord(
            byte[] token,
            string fileKey,
            ClientRecord client,
            NfsDelegationKind kind,
            byte[] fileHandle,
            string exportPath,
            string sourcePath,
            ulong grantChange,
            DateTimeOffset grantedUtc)
        {
            Token = Nfs40StateManager.CloneBytes(token);
            TokenKey = Convert.ToHexString(token);
            FileKey = fileKey;
            Client = client;
            Kind = kind;
            FileHandle = Nfs40StateManager.CloneBytes(fileHandle);
            ExportPath = exportPath;
            SourcePath = sourcePath;
            GrantChange = grantChange;
            ReportedChange = grantChange;
            GrantedUtc = grantedUtc;
        }

        /// <summary>
        /// Gets the client the delegation belongs to: RFC 7530 Section 10.2, a delegation is made to the client as a whole,
        /// so it outlives the OPEN that obtained it and is ended only by DELEGRETURN, revocation, or the client's lease.
        /// </summary>
        internal ClientRecord Client { get; }

        internal string FileKey { get; set; }

        internal string ExportPath { get; set; }

        internal string SourcePath { get; set; }

        /// <summary>Gets the filehandle CB_RECALL and CB_GETATTR name (RFC 7530 Sections 18.1 and 18.2).</summary>
        internal byte[] FileHandle { get; }

        internal NfsDelegationKind Kind { get; }

        internal DateTimeOffset GrantedUtc { get; }

        /// <summary>Gets or sets the change attribute recorded at grant, sc in RFC 7530 Section 10.4.3.</summary>
        internal ulong GrantChange { get; set; }

        /// <summary>Gets or sets the last change value returned for the file while it is modified at the client (nsc).</summary>
        internal ulong ReportedChange { get; set; }

        /// <summary>Gets or sets a value indicating whether CB_GETATTR showed the client holds modified data.</summary>
        internal bool Modified { get; set; }

        internal bool RecallRequested { get; set; }

        internal DateTimeOffset? RecallRequestedUtc { get; set; }

        internal DateTimeOffset? LastRecallAttemptUtc { get; set; }

        /// <summary>Gets or sets a value indicating whether the client answered CB_RECALL with NFS4_OK.</summary>
        internal bool RecallAcknowledged { get; set; }

        internal bool RecallInFlight { get; set; }

        internal int RecallAttempts { get; set; }

        internal uint StateSequenceId { get; set; } = 1U;

        internal byte[] Token { get; }

        internal string TokenKey { get; }

        internal stateid4 CreateStateId()
        {
            return Nfs40StateManager.CreateStateId(StateSequenceId, Token);
        }
    }

    internal sealed class LockStateRecord
    {
        internal LockStateRecord(
            byte[] token,
            string fileKey,
            NfsFileHandleTarget target,
            ulong offset,
            ulong length,
            bool exclusive,
            OpenStateRecord openState,
            LockOwnerRecord owner)
        {
            Token = Nfs40StateManager.CloneBytes(token);
            TokenKey = Convert.ToHexString(token);
            FileKey = fileKey;
            Target = new NfsFileHandleTarget(target.ExportPath, target.SourcePath, target.StableIdentity);
            Offset = offset;
            Length = length;
            Exclusive = exclusive;
            OpenState = openState;
            Owner = owner;
        }

        internal bool Exclusive { get; }

        internal string FileKey { get; set; }

        /// <summary>
        /// Gets a value indicating whether the lock stateid still holds a byte range. A partial LOCKU leaves the rest
        /// held, so this follows <see cref="Ranges"/> rather than the last operation.
        /// </summary>
        internal bool HasActiveLocks => Ranges.Count > 0;

        /// <summary>
        /// Gets the byte ranges the lock stateid holds, merged and in ascending order.
        /// </summary>
        internal List<Nfs40HeldLockRange> Ranges { get; } = new List<Nfs40HeldLockRange>();

        internal ulong Length { get; }

        internal ulong Offset { get; }

        internal OpenStateRecord OpenState { get; }

        internal LockOwnerRecord Owner { get; }

        internal uint StateSequenceId { get; set; } = 1U;

        internal NfsFileHandleTarget Target { get; set; }

        internal byte[] Token { get; }

        internal string TokenKey { get; }

        internal stateid4 CreateStateId()
        {
            return Nfs40StateManager.CreateStateId(StateSequenceId, Token);
        }
    }
}
