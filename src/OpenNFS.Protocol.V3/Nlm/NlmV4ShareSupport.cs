namespace OpenNFS.Protocol.V3.Nlm
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Nlm.LockAdapters;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// DOS-style share reservations for NLMPROC4_SHARE and NLMPROC4_UNSHARE (RFC 1813 6.1 and 6.2; X/Open XNFS
    /// Chapter 10, "nlm_share"). A share holds an access mode (fsh4_access) and a deny mode (fsh4_mode) on a file;
    /// a new share conflicts when its access meets another owner's deny mode or its deny mode meets another owner's
    /// access. Shares live in memory for the life of the server; FREE_ALL drops a caller's shares.
    /// </summary>
    internal sealed class NlmV4ShareSupport
    {
        private readonly OpenNfsServer _Server;

        private readonly object _SyncRoot = new object();

        private readonly Dictionary<string, List<ShareEntry>> _Shares = new Dictionary<string, List<ShareEntry>>(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new instance of the <see cref="NlmV4ShareSupport"/> class.
        /// </summary>
        /// <param name="server">The server.</param>
        internal NlmV4ShareSupport(OpenNfsServer server)
        {
            _Server = server ?? throw new ArgumentNullException(nameof(server));
        }

        /// <summary>
        /// Handles SHARE.
        /// </summary>
        /// <param name="arguments">The decoded arguments.</param>
        /// <param name="inGracePeriod">Whether non-reclaim requests are refused because the server is in its grace period.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal async Task<nlm4_shareres> ShareAsync(nlm4_shareargs arguments, bool inGracePeriod, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            nlm4_share share = arguments.share ?? throw new System.IO.InvalidDataException("The NLM v4 SHARE payload omitted nlm4_share.");
            byte[] cookie = arguments.cookie?.Value ?? Array.Empty<byte>();
            if (inGracePeriod && !arguments.reclaim)
            {
                return Result(cookie, nlm4_stats.NLM4_DENIED_GRACE_PERIOD);
            }

            ResolvedShare? resolved = await ResolveAsync(share, cancellationToken).ConfigureAwait(false);
            if (resolved is null)
            {
                return Result(cookie, nlm4_stats.NLM4_STALE_FH);
            }

            int access = (int)(share.access ?? fsh4_access.fsa_NONE);
            int deny = (int)(share.mode ?? fsh4_mode.fsm_DN);
            if ((access & (int)fsh4_access.fsa_W) != 0
                && await Nfs3ReadOnlyExportSupport.IsReadOnlyAsync(_Server, resolved.Target, cancellationToken).ConfigureAwait(false))
            {
                return Result(cookie, nlm4_stats.NLM4_ROFS);
            }

            lock (_SyncRoot)
            {
                if (!_Shares.TryGetValue(resolved.FileKey, out List<ShareEntry>? entries))
                {
                    entries = new List<ShareEntry>();
                    _Shares[resolved.FileKey] = entries;
                }

                for (int index = 0; index < entries.Count; index++)
                {
                    ShareEntry existing = entries[index];
                    if (existing.Owner == resolved.Owner)
                    {
                        continue;
                    }

                    if ((access & existing.Deny) != 0 || (deny & existing.Access) != 0)
                    {
                        return Result(cookie, nlm4_stats.NLM4_DENIED);
                    }
                }

                entries.RemoveAll(entry => entry.Owner == resolved.Owner);
                entries.Add(new ShareEntry(resolved.Owner, access, deny));
            }

            return Result(cookie, nlm4_stats.NLM4_GRANTED);
        }

        /// <summary>
        /// Handles UNSHARE: removes the caller's share on the file. Removing a share that does not exist succeeds.
        /// </summary>
        /// <param name="arguments">The decoded arguments.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal async Task<nlm4_shareres> UnshareAsync(nlm4_shareargs arguments, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            nlm4_share share = arguments.share ?? throw new System.IO.InvalidDataException("The NLM v4 UNSHARE payload omitted nlm4_share.");
            byte[] cookie = arguments.cookie?.Value ?? Array.Empty<byte>();
            ResolvedShare? resolved = await ResolveAsync(share, cancellationToken).ConfigureAwait(false);
            if (resolved is null)
            {
                return Result(cookie, nlm4_stats.NLM4_STALE_FH);
            }

            lock (_SyncRoot)
            {
                if (_Shares.TryGetValue(resolved.FileKey, out List<ShareEntry>? entries))
                {
                    entries.RemoveAll(entry => entry.Owner == resolved.Owner);
                    if (entries.Count == 0)
                    {
                        _Shares.Remove(resolved.FileKey);
                    }
                }
            }

            return Result(cookie, nlm4_stats.NLM4_GRANTED);
        }

        /// <summary>
        /// Drops every share held by a caller name (FREE_ALL).
        /// </summary>
        /// <param name="callerName">The caller name.</param>
        internal void ReleaseAll(string callerName)
        {
            string prefix = callerName + "\n";
            lock (_SyncRoot)
            {
                List<string> emptied = new List<string>();
                foreach (KeyValuePair<string, List<ShareEntry>> pair in _Shares)
                {
                    pair.Value.RemoveAll(entry => entry.Owner.StartsWith(prefix, StringComparison.Ordinal));
                    if (pair.Value.Count == 0)
                    {
                        emptied.Add(pair.Key);
                    }
                }

                foreach (string key in emptied)
                {
                    _Shares.Remove(key);
                }
            }
        }

        /// <summary>
        /// The reply to a SHARE or UNSHARE the host or the state store failed.
        /// </summary>
        /// <param name="arguments">The call.</param>
        /// <param name="disposition">The mapped failure.</param>
        /// <returns>The reply.</returns>
        internal static nlm4_shareres CreateFailure(nlm4_shareargs arguments, NfsLockDisposition disposition)
        {
            return Result(arguments.cookie?.Value ?? Array.Empty<byte>(), NlmLockingAdapter.MapDisposition(disposition));
        }

        private static nlm4_shareres Result(byte[] cookie, nlm4_stats status)
        {
            return new nlm4_shareres
            {
                cookie = new netobj { Value = cookie },
                stat = status,
                sequence = new int32 { Value = 0 },
            };
        }

        private async Task<ResolvedShare?> ResolveAsync(nlm4_share share, CancellationToken cancellationToken)
        {
            byte[] fileHandle = NlmLockingAdapter.ReadRequiredNetObject(share.fh, "nlm4_share.fh");
            byte[] ownerHandle = NlmLockingAdapter.ReadRequiredNetObject(share.oh, "nlm4_share.oh", allowEmpty: true);
            NfsFileHandleResolution resolution =
                await _Server.ResolveFileHandleAsync(new NfsFileHandle(fileHandle), cancellationToken).ConfigureAwait(false);
            if (!resolution.Found || resolution.Target is null)
            {
                return null;
            }

            NfsGetPathInfoResponse pathInfo = await _Server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                new NfsGetPathInfoRequest(resolution.Target.SourcePath, cancellationToken)).ConfigureAwait(false);
            if (!pathInfo.PathInfo.Exists)
            {
                return null;
            }

            string callerName = share.caller_name ?? string.Empty;
            return new ResolvedShare(
                resolution.Target,
                resolution.Target.ExportPath + "\n" + resolution.Target.SourcePath,
                callerName + "\n" + Convert.ToHexString(ownerHandle));
        }

        private sealed class ShareEntry
        {
            internal ShareEntry(string owner, int access, int deny)
            {
                Owner = owner;
                Access = access;
                Deny = deny;
            }

            internal string Owner { get; }

            internal int Access { get; }

            internal int Deny { get; }
        }

        private sealed class ResolvedShare
        {
            internal ResolvedShare(NfsFileHandleTarget target, string fileKey, string owner)
            {
                Target = target;
                FileKey = fileKey;
                Owner = owner;
            }

            internal NfsFileHandleTarget Target { get; }

            internal string FileKey { get; }

            internal string Owner { get; }
        }
    }
}
