namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.State;

    /// <summary>
    /// Serializes operations on one name: an OPEN holds the name of the file it opens from the moment it resolves the
    /// name until its open state is recorded, and a REMOVE or a RENAME holds the names it removes or replaces from the
    /// moment it checks for open state until the host has removed the entry. Either the OPEN comes first, and the
    /// removal sees its state and keeps the file (RFC 7530 16.25, RFC 8881 18.25), or the removal comes first, and
    /// the OPEN finds no such name. A flow that already holds a name (an OPEN that removes the entry it is about to
    /// create again) acquires it again without waiting. Thread safe.
    /// </summary>
    internal sealed class NfsSourcePathLockTable
    {
        private static readonly AsyncLocal<ImmutableHashSet<string>?> _HeldByFlow = new AsyncLocal<ImmutableHashSet<string>?>();

        private readonly object _Sync = new object();
        private readonly Dictionary<string, NfsSourcePathLockEntry> _Entries = new Dictionary<string, NfsSourcePathLockEntry>(StringComparer.Ordinal);

        /// <summary>
        /// Acquires the names, in ordinal order so two flows that need the same names cannot deadlock.
        /// </summary>
        /// <param name="sourcePaths">Source paths; null and empty values are ignored, duplicates are acquired once.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <returns>The held names; call <see cref="NfsSourcePathLock.EnterFlow"/> right after the await, and dispose to release them.</returns>
        internal async Task<NfsSourcePathLock> AcquireAsync(IReadOnlyList<string?> sourcePaths, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sourcePaths);
            ImmutableHashSet<string> heldBefore = _HeldByFlow.Value ?? ImmutableHashSet.Create<string>(StringComparer.Ordinal);
            SortedSet<string> keys = new SortedSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < sourcePaths.Count; index++)
            {
                string? sourcePath = sourcePaths[index];
                if (!string.IsNullOrEmpty(sourcePath))
                {
                    string key = NfsStateSourcePaths.Normalize(sourcePath);
                    if (!heldBefore.Contains(key))
                    {
                        keys.Add(key);
                    }
                }
            }

            List<NfsSourcePathLockEntry> acquired = new List<NfsSourcePathLockEntry>(keys.Count);
            try
            {
                foreach (string key in keys)
                {
                    NfsSourcePathLockEntry entry;
                    lock (_Sync)
                    {
                        if (!_Entries.TryGetValue(key, out NfsSourcePathLockEntry? existing))
                        {
                            existing = new NfsSourcePathLockEntry(key);
                            _Entries[key] = existing;
                        }

                        existing.References++;
                        entry = existing;
                    }

                    try
                    {
                        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        Dereference(entry);
                        throw;
                    }

                    acquired.Add(entry);
                }
            }
            catch
            {
                Release(acquired);
                throw;
            }

            return new NfsSourcePathLock(this, acquired, heldBefore, heldBefore.Union(keys));
        }

        /// <summary>
        /// Marks the names as held by the calling flow, so calls it makes afterwards acquire them again without waiting.
        /// Must be called synchronously by the method that awaited <see cref="AcquireAsync"/>, because a value set inside
        /// an async method does not flow back to its caller.
        /// </summary>
        internal static void EnterFlow(ImmutableHashSet<string> held)
        {
            _HeldByFlow.Value = held;
        }

        internal void Release(IReadOnlyList<NfsSourcePathLockEntry> entries, ImmutableHashSet<string> heldBefore)
        {
            _HeldByFlow.Value = heldBefore;
            Release(entries);
        }

        private void Release(IReadOnlyList<NfsSourcePathLockEntry> entries)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                entries[index].Gate.Release();
                Dereference(entries[index]);
            }
        }

        private void Dereference(NfsSourcePathLockEntry entry)
        {
            lock (_Sync)
            {
                entry.References--;
                if (entry.References == 0)
                {
                    _Entries.Remove(entry.Key);
                    entry.Gate.Dispose();
                }
            }
        }
    }
}
