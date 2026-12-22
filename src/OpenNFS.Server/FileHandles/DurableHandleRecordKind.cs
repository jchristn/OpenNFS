namespace OpenNFS.Server.FileHandles
{
    /// <summary>
    /// The kinds of record in the durable filehandle log.
    /// </summary>
    internal enum DurableHandleRecordKind : byte
    {
        /// <summary>
        /// A namespace node: its id, its parent's id, and its name. A later record for the same id moves it.
        /// </summary>
        Node = 1,

        /// <summary>
        /// A namespace node was removed; handles that name it, or anything under it, are stale.
        /// </summary>
        NodeRemoved = 2,

        /// <summary>
        /// A filehandle: its id, the node it names, the export, and the stable identity it was minted with.
        /// </summary>
        Handle = 3,

        /// <summary>
        /// The next node and handle ids, written first in a compacted log so ids are never reused.
        /// </summary>
        Counters = 4,
    }
}
