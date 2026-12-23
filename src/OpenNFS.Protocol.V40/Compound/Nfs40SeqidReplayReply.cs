namespace OpenNFS.Protocol.V40.Compound
{
    using System;

    /// <summary>
    /// A cached reply of a seqid-bearing operation (RFC 7530 9.1.9): the operation result and, for an OPEN, the current
    /// filehandle the OPEN left, which a replay sets again.
    /// </summary>
    internal sealed class Nfs40SeqidReplayReply
    {
        internal Nfs40SeqidReplayReply(Nfs40CompoundOperationResult result, Nfs40CompoundResolvedHandle? currentHandle)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
            CurrentHandle = currentHandle;
        }

        internal Nfs40CompoundResolvedHandle? CurrentHandle { get; }

        internal Nfs40CompoundOperationResult Result { get; }
    }
}
