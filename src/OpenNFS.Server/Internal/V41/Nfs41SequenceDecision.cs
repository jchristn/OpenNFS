namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The outcome of evaluating a SEQUENCE operation.
    /// </summary>
    internal sealed class Nfs41SequenceDecision
    {
        internal Nfs41SequenceDecision(
            Nfs41SequenceDisposition disposition,
            SEQUENCE4res result,
            Nfs41SessionRecord? session,
            uint slotId,
            bool cacheThis,
            byte[]? cachedReply)
        {
            Disposition = disposition;
            Result = result;
            Session = session;
            SlotId = slotId;
            CacheThis = cacheThis;
            CachedReply = cachedReply;
        }

        internal Nfs41SequenceDisposition Disposition { get; }

        internal SEQUENCE4res Result { get; }

        internal Nfs41SessionRecord? Session { get; }

        internal uint SlotId { get; }

        internal bool CacheThis { get; }

        internal byte[]? CachedReply { get; }
    }
}
