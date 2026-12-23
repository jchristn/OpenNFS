namespace OpenNFS.Server.Delegations
{
    /// <summary>
    /// Describes why a previously granted delegation is being recalled (RFC 7530 Section 10.4.4 and RFC 8881 Section
    /// 10.4.4). The values are stable; new reasons are only ever added.
    /// </summary>
    public enum NfsDelegationRecallReason
    {
        /// <summary>Another client opened the file in a way that conflicts with the delegation.</summary>
        OpenConflict = 0,

        /// <summary>Another client, or a special stateid, wrote to the file.</summary>
        Write = 1,

        /// <summary>Another client read the file with a special stateid while a write delegation was held.</summary>
        Read = 2,

        /// <summary>Another client changed the file's attributes (SETATTR).</summary>
        SetAttributes = 3,

        /// <summary>The file was removed.</summary>
        Remove = 4,

        /// <summary>The file was renamed, or another file was renamed over it.</summary>
        Rename = 5,

        /// <summary>A link to the file was made (the numlinks attribute changes).</summary>
        Link = 6,

        /// <summary>
        /// The host asked for the recall through <see cref="OpenNfsServer.RecallDelegationsAsync(NfsFileHandleTarget, NfsDelegationRecallReason, System.Threading.CancellationToken)"/>,
        /// for a change made by another protocol or another node.
        /// </summary>
        External = 7,

        /// <summary>Another server instance sharing the state store asked for the recall.</summary>
        RemoteConflict = 8,

        /// <summary>The server recalled the delegation to free resources (NFSv4.1 CB_RECALL_ANY, RFC 8881 Section 20.6).</summary>
        Resources = 9,
    }
}
