namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;

    /// <summary>
    /// Names held in a <see cref="NfsSourcePathLockTable"/>; disposing releases them. Dispose once, in the flow that
    /// acquired them.
    /// </summary>
    internal sealed class NfsSourcePathLock : IDisposable
    {
        private readonly NfsSourcePathLockTable? _Table;
        private readonly IReadOnlyList<NfsSourcePathLockEntry> _Entries;
        private readonly ImmutableHashSet<string>? _HeldBefore;
        private readonly ImmutableHashSet<string>? _HeldAfter;
        private bool _Disposed;

        internal NfsSourcePathLock(NfsSourcePathLockTable table, IReadOnlyList<NfsSourcePathLockEntry> entries, ImmutableHashSet<string> heldBefore, ImmutableHashSet<string> heldAfter)
        {
            _Table = table;
            _Entries = entries;
            _HeldBefore = heldBefore;
            _HeldAfter = heldAfter;
        }

        private NfsSourcePathLock()
        {
            _Entries = Array.Empty<NfsSourcePathLockEntry>();
        }

        /// <summary>Gets a lock that holds nothing, for servers that keep no removed files.</summary>
        internal static NfsSourcePathLock None { get; } = new NfsSourcePathLock();

        /// <summary>
        /// Marks the names as held by the calling flow. Call it synchronously, right after awaiting the acquisition, in the
        /// method that disposes the lock.
        /// </summary>
        internal void EnterFlow()
        {
            if (_HeldAfter is not null)
            {
                NfsSourcePathLockTable.EnterFlow(_HeldAfter);
            }
        }

        public void Dispose()
        {
            if (_Disposed || _Table is null)
            {
                return;
            }

            _Disposed = true;
            _Table.Release(_Entries, _HeldBefore!);
        }
    }
}
