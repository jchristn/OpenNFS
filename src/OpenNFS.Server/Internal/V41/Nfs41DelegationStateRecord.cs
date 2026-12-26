namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Server.Delegations;

    /// <summary>
    /// A read or write open delegation granted to an NFSv4.1 client (RFC 8881 Section 10.2). It belongs to the client, not
    /// to the open that obtained it, and ends with DELEGRETURN, revocation (then FREE_STATEID), or the client's lease.
    /// </summary>
    internal sealed class Nfs41DelegationStateRecord : Nfs41StateRecord
    {
        internal Nfs41DelegationStateRecord(
            byte[] other,
            Nfs41ClientRecord client,
            Nfs41ResolvedHandle handle,
            NfsDelegationKind delegationKind,
            ulong grantChange,
            DateTimeOffset grantedUtc)
            : base(Nfs41StateKind.Delegation, other, client, handle.FileKey)
        {
            Handle = handle;
            StoreFileKey = handle.StoreFileKey;
            DelegationKind = delegationKind;
            GrantChange = grantChange;
            ReportedChange = grantChange;
            GrantedUtc = grantedUtc;
        }

        internal Nfs41ResolvedHandle Handle { get; }

        internal string StoreFileKey { get; }

        internal NfsDelegationKind DelegationKind { get; }

        internal DateTimeOffset GrantedUtc { get; }

        /// <summary>Gets or sets the state-store key of the delegation, or null before it is recorded.</summary>
        internal string? StoreKey { get; set; }

        /// <summary>Gets or sets the change attribute recorded at grant (RFC 8881 Section 10.4.3, sc).</summary>
        internal ulong GrantChange { get; set; }

        /// <summary>Gets or sets the last change value reported while the file is modified at the client.</summary>
        internal ulong ReportedChange { get; set; }

        internal bool Modified { get; set; }

        /// <summary>Gets or sets the last CB_GETATTR answer: client size, or null.</summary>
        internal ulong? CallbackSize { get; set; }

        /// <summary>Gets or sets the last CB_GETATTR answer: client change, or null.</summary>
        internal ulong? CallbackChange { get; set; }

        /// <summary>Gets or sets when the last CB_GETATTR answer arrived.</summary>
        internal DateTimeOffset? CallbackAttributesUtc { get; set; }

        internal bool CallbackAttributesInFlight { get; set; }

        internal bool RecallRequested { get; set; }

        internal DateTimeOffset? RecallRequestedUtc { get; set; }

        internal DateTimeOffset? LastRecallAttemptUtc { get; set; }

        internal bool RecallAcknowledged { get; set; }

        internal bool RecallInFlight { get; set; }

        internal int RecallAttempts { get; set; }

        internal byte[] FileHandleBytes => Handle.FileHandle.ToArray();
    }
}
