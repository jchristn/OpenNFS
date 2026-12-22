namespace OpenNFS.Protocol.V40.State
{
    using System;

    /// <summary>
    /// The last reply of a state-owner (RFC 7530 9.1.9): the seqid it answered, the encoded request it answered, and the
    /// reply the compound layer returns again when the same request arrives with the same seqid.
    /// </summary>
    internal sealed class Nfs40SeqidReplayEntry
    {
        internal Nfs40SeqidReplayEntry(uint sequenceId, byte[] request, object reply)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(reply);
            SequenceId = sequenceId;
            Request = request;
            Reply = reply;
        }

        internal object Reply { get; }

        internal byte[] Request { get; }

        internal uint SequenceId { get; }
    }
}
