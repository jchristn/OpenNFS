namespace OpenNFS.Protocol.V3.Nlm
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;

    /// <summary>
    /// The byte-range locks the NLM v4 service granted, by caller name, so NLMPROC4_FREE_ALL (RFC 1813 6.2;
    /// X/Open XNFS Chapter 10, "nlm_free_all") can release every lock a rebooted client held.
    /// </summary>
    internal sealed class NlmV4HeldLockRegistry
    {
        private readonly object _SyncRoot = new object();

        private readonly List<NfsLockRequest> _Held = new List<NfsLockRequest>();

        /// <summary>
        /// Records a granted LOCK.
        /// </summary>
        /// <param name="request">The granted lock request.</param>
        internal void RecordGranted(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            lock (_SyncRoot)
            {
                _Held.Add(request);
            }
        }

        /// <summary>
        /// Forgets the recorded locks of the same owner and file that a granted UNLOCK covers completely.
        /// </summary>
        /// <param name="unlock">The granted unlock request.</param>
        internal void RecordUnlocked(NfsLockRequest unlock)
        {
            ArgumentNullException.ThrowIfNull(unlock);
            lock (_SyncRoot)
            {
                _Held.RemoveAll(held => SameOwnerAndFile(held, unlock) && Covers(unlock.Range, held.Range));
            }
        }

        /// <summary>
        /// Removes and returns UNLOCK requests for every recorded lock of a caller name.
        /// </summary>
        /// <param name="callerName">The caller name from nlm4_notify.</param>
        /// <param name="cancellationToken">Cancellation token for the unlock requests.</param>
        /// <returns>The unlock requests to process.</returns>
        internal IReadOnlyList<NfsLockRequest> TakeUnlocksFor(string callerName, CancellationToken cancellationToken)
        {
            List<NfsLockRequest> unlocks = new List<NfsLockRequest>();
            lock (_SyncRoot)
            {
                for (int index = _Held.Count - 1; index >= 0; index--)
                {
                    NfsLockRequest held = _Held[index];
                    if (!string.Equals(held.Owner.CallerName, callerName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    _Held.RemoveAt(index);
                    unlocks.Add(new NfsLockRequest(
                        NfsLockOperation.Unlock,
                        held.Target,
                        held.Owner,
                        held.Range,
                        held.Exclusive,
                        block: false,
                        reclaim: false,
                        held.State,
                        cancellationToken));
                }
            }

            return unlocks;
        }

        private static bool SameOwnerAndFile(NfsLockRequest left, NfsLockRequest right)
        {
            return string.Equals(left.Owner.CallerName, right.Owner.CallerName, StringComparison.Ordinal)
                && left.Owner.ProcessId == right.Owner.ProcessId
                && left.Owner.OwnerHandle.Span.SequenceEqual(right.Owner.OwnerHandle.Span)
                && string.Equals(left.Target.ExportPath, right.Target.ExportPath, StringComparison.Ordinal)
                && string.Equals(left.Target.SourcePath, right.Target.SourcePath, StringComparison.Ordinal);
        }

        private static bool Covers(NfsLockRange outer, NfsLockRange inner)
        {
            if (inner.Offset < outer.Offset)
            {
                return false;
            }

            if (outer.Length == 0)
            {
                return true;
            }

            if (inner.Length == 0)
            {
                return false;
            }

            ulong outerEnd = outer.Offset + outer.Length;
            ulong innerEnd = inner.Offset + inner.Length;
            return outerEnd >= outer.Offset && innerEnd <= outerEnd;
        }
    }
}
