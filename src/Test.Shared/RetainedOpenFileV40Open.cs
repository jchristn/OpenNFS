namespace Test.Shared
{
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// An NFSv4.0 open of the retained-open-file fixture's file: its handle, its open stateid, and the open-owner seqid
    /// the next CLOSE uses.
    /// </summary>
    internal sealed class RetainedOpenFileV40Open
    {
        internal RetainedOpenFileV40Open(byte[] handle, stateid4 stateId, uint nextSequence)
        {
            Handle = handle;
            StateId = stateId;
            NextSequence = nextSequence;
        }

        internal byte[] Handle { get; }

        internal stateid4 StateId { get; }

        internal uint NextSequence { get; }
    }
}
