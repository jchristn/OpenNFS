namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The server-side record behind one non-special stateid "other" value (RFC 8881 Section 8.2.4).
    /// </summary>
    internal abstract class Nfs41StateRecord
    {
        protected Nfs41StateRecord(Nfs41StateKind kind, byte[] other, Nfs41ClientRecord client, string fileKey)
        {
            ArgumentNullException.ThrowIfNull(other);
            ArgumentNullException.ThrowIfNull(client);
            ArgumentException.ThrowIfNullOrEmpty(fileKey);
            Kind = kind;
            Other = other;
            OtherKey = Convert.ToHexString(other);
            Client = client;
            FileKey = fileKey;
            SequenceId = 1U;
        }

        internal Nfs41StateKind Kind { get; }

        internal byte[] Other { get; }

        internal string OtherKey { get; }

        internal Nfs41ClientRecord Client { get; }

        internal string FileKey { get; set; }

        internal uint SequenceId { get; private set; }

        internal nfsstat4 RevokedStatus { get; set; } = nfsstat4.NFS4_OK;

        internal bool IsRevoked => RevokedStatus != nfsstat4.NFS4_OK;

        internal void IncrementSequence()
        {
            // RFC 8881 8.2.2: the seqid wraps from NFS4_UINT32_MAX to one, never zero.
            SequenceId = SequenceId == uint.MaxValue ? 1U : SequenceId + 1U;
        }

        internal void RestoreSequence(uint sequenceId)
        {
            SequenceId = sequenceId;
        }

        internal stateid4 ToStateId()
        {
            return new stateid4 { seqid = SequenceId, other = (byte[])Other.Clone() };
        }
    }
}
