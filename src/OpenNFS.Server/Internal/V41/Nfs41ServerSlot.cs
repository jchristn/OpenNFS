namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// One fore-channel slot of a session reply cache (RFC 8881 Section 2.10.6.1).
    /// </summary>
    internal sealed class Nfs41ServerSlot
    {
        internal uint SequenceId { get; set; }

        internal bool InProgress { get; set; }

        /// <summary>True once a request completed on the slot (sequence ID 0 has the contrived SEQ_MISORDERED reply).</summary>
        internal bool HasReply { get; set; }

        /// <summary>The cached encoded COMPOUND4res, or null when the reply was not cached.</summary>
        internal byte[]? CachedReply { get; set; }

        /// <summary>The principal of the request that last executed on the slot, used to detect false retries.</summary>
        internal string? Principal { get; set; }
    }
}
