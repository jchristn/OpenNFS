namespace OpenNFS.Server.Internal.State
{
    using System.Threading;

    /// <summary>
    /// One name of a <see cref="NfsSourcePathLockTable"/>: its gate and the number of flows holding or waiting for it.
    /// </summary>
    internal sealed class NfsSourcePathLockEntry
    {
        internal NfsSourcePathLockEntry(string key)
        {
            Key = key;
        }

        internal string Key { get; }

        internal SemaphoreSlim Gate { get; } = new SemaphoreSlim(1, 1);

        /// <summary>Gets or sets the number of flows holding or waiting; guarded by the table's lock.</summary>
        internal int References { get; set; }
    }
}
