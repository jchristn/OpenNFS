namespace Test.Shared.Compliance
{
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// A confirmed NFSv4.0 open: the filehandle, the current open stateid, the next open-owner seqid, and the OPEN reply.
    /// </summary>
    internal sealed class Nfs40OpenedFile
    {
        internal Nfs40OpenedFile(byte[] handle, stateid4 stateId, uint nextSeqid, OPEN4resok openResult)
        {
            Handle = handle;
            StateId = stateId;
            NextSeqid = nextSeqid;
            OpenResult = openResult;
        }

        internal byte[] Handle { get; }

        internal stateid4 StateId { get; set; }

        internal uint NextSeqid { get; set; }

        internal OPEN4resok OpenResult { get; }
    }
}
