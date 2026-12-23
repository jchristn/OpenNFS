namespace Test.Shared.Compliance
{
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// The result of a { SEQUENCE, PUTROOTFH, OPEN, GETFH } COMPOUND in the NFSv4.1 delegation cases.
    /// </summary>
    internal sealed class NfsV41DelegatedOpen
    {
        internal NfsV41DelegatedOpen(COMPOUND4res result)
        {
            Result = result;
            Status = result.status ?? nfsstat4.NFS4ERR_SERVERFAULT;
            if (Status == nfsstat4.NFS4_OK)
            {
                OPEN4resok open = result.resarray![2].opopen!.resok4!;
                StateId = open.stateid!;
                Delegation = open.delegation!;
                Handle = result.resarray[3].opgetfh!.resok4!.@object!.Value!;
            }
        }

        internal COMPOUND4res Result { get; }

        internal nfsstat4 Status { get; }

        internal stateid4 StateId { get; } = new stateid4 { seqid = 0U, other = new byte[12] };

        internal open_delegation4 Delegation { get; } = new open_delegation4 { delegation_type = open_delegation_type4.OPEN_DELEGATE_NONE };

        internal byte[] Handle { get; } = System.Array.Empty<byte>();

        internal open_delegation_type4 Type => Delegation.delegation_type ?? open_delegation_type4.OPEN_DELEGATE_NONE;

        /// <summary>Gets the delegation stateid, or null when none was granted.</summary>
        internal stateid4? DelegationStateId => Delegation.read?.stateid ?? Delegation.write?.stateid;

        internal why_no_delegation4? WhyNone => Delegation.od_whynone?.ond_why;

        internal void ExpectOk(string label)
        {
            Nfs41WireAssert.True(Status == nfsstat4.NFS4_OK, label + ": expected NFS4_OK, got " + Status + ".");
        }
    }
}
