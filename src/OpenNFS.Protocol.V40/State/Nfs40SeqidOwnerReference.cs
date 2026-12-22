namespace OpenNFS.Protocol.V40.State
{
    /// <summary>
    /// The open-owner or lock-owner whose seqid a seqid-bearing operation uses (RFC 7530 9.1.3), with that seqid.
    /// </summary>
    internal sealed class Nfs40SeqidOwnerReference
    {
        internal Nfs40SeqidOwnerReference(OpenOwnerRecord openOwner, uint sequenceId)
        {
            OpenOwner = openOwner;
            SequenceId = sequenceId;
        }

        internal Nfs40SeqidOwnerReference(LockOwnerRecord lockOwner, uint sequenceId)
        {
            LockOwner = lockOwner;
            SequenceId = sequenceId;
        }

        internal ClientRecord Client => OpenOwner?.Client ?? LockOwner!.Client;

        internal Nfs40SeqidReplayEntry? LastReply
        {
            get => OpenOwner is not null ? OpenOwner.LastReply : LockOwner!.LastReply;
            set
            {
                if (OpenOwner is not null)
                {
                    OpenOwner.LastReply = value;
                }
                else
                {
                    LockOwner!.LastReply = value;
                }
            }
        }

        internal LockOwnerRecord? LockOwner { get; }

        internal uint NextExpectedSequenceId
        {
            get => OpenOwner is not null ? OpenOwner.NextExpectedSequenceId : LockOwner!.NextExpectedSequenceId;
            set
            {
                if (OpenOwner is not null)
                {
                    OpenOwner.NextExpectedSequenceId = value;
                }
                else
                {
                    LockOwner!.NextExpectedSequenceId = value;
                }
            }
        }

        internal OpenOwnerRecord? OpenOwner { get; }

        internal uint SequenceId { get; }
    }
}
