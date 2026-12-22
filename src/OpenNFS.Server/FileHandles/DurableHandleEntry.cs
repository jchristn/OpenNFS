namespace OpenNFS.Server.FileHandles
{
    /// <summary>
    /// A record of the durable filehandle log and the offset it was read from.
    /// </summary>
    internal sealed class DurableHandleEntry
    {
        internal DurableHandleEntry(DurableHandleRecord record, long offset)
        {
            Record = record;
            Offset = offset;
        }

        internal DurableHandleRecord Record { get; }

        internal long Offset { get; }
    }
}
