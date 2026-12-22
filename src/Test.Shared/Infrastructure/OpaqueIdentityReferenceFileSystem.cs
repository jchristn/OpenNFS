namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// In-memory reference file system for the opaque-identity seam. Source identifiers are object IDs (<c>n:1</c>,
    /// <c>n:2</c>, ...) that carry no path structure, so any attempt by the library to split, combine, or compare them as
    /// paths produces an identifier this file system never issued, which <see cref="UnknownSourceIds"/> records.
    /// It implements <see cref="INfsObjectIdentity"/> (parents, export membership, retain/release so unlinked open files
    /// stay readable), <see cref="INfsDirectoryPaging"/> (stable per-entry cookies, a per-directory verifier that
    /// <see cref="InvalidateCookies"/> changes), <see cref="INfsAttributeMutation"/>, and <see cref="INfsLocking"/> (byte-range
    /// locks keyed by the stable identity in the filehandle target, so they follow the object across renames). Writes from
    /// <see cref="DeniedUserId"/> are refused, so tests can check that the caller context reaches the host.
    /// Thread safe: every member takes one lock.
    /// </summary>
    internal sealed class OpaqueIdentityReferenceFileSystem : INfsFileSystem, INfsObjectIdentity, INfsDirectoryPaging, INfsAttributeMutation, INfsLocking
    {
        internal const string RootId = "n:1";
        internal const string IdentityScheme = "reference-object";
        private const string AbsentId = "absent";
        private static readonly DateTimeOffset ClockBaseUtc = new DateTimeOffset(2026, 01, 01, 00, 00, 00, TimeSpan.Zero);
        private readonly object _SyncRoot = new object();
        private readonly Dictionary<string, OpaqueReferenceNode> _Nodes = new Dictionary<string, OpaqueReferenceNode>(StringComparer.Ordinal);
        private readonly HashSet<string> _IssuedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _UnknownSourceIds = new List<string>();
        private readonly List<NfsCallerContext?> _WriteCallers = new List<NfsCallerContext?>();
        private readonly List<string> _ReferenceEvents = new List<string>();
        private readonly InMemoryNfsLockManager _LockManager = new InMemoryNfsLockManager();
        private long _NextId = 1L;
        private long _ClockTicks = ClockBaseUtc.UtcTicks;

        internal OpaqueIdentityReferenceFileSystem()
        {
            _IssuedIds.Add(AbsentId);
            OpaqueReferenceNode root = CreateNodeUnlocked(NfsPathKind.Directory);
            root.IsLinked = true;
            root.Mode = 0x1FFU;
        }

        /// <summary>
        /// Gets or sets the AUTH_SYS uid whose writes are refused with <see cref="UnauthorizedAccessException"/>. Default 1000.
        /// </summary>
        internal uint DeniedUserId { get; set; } = 1000U;

        /// <summary>
        /// Gets the source identifiers the library passed that this file system never issued.
        /// </summary>
        internal IReadOnlyList<string> UnknownSourceIds
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _UnknownSourceIds.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets the caller context of every write request, in order.
        /// </summary>
        internal IReadOnlyList<NfsCallerContext?> WriteCallers
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _WriteCallers.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets retain and release calls as <c>retain:id</c> / <c>release:id</c>.
        /// </summary>
        internal IReadOnlyList<string> ReferenceEvents
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _ReferenceEvents.ToArray();
                }
            }
        }

        /// <summary>
        /// Creates an object directly, bypassing NFS, and returns its identifier.
        /// </summary>
        internal string Seed(string parentId, string name, NfsPathKind kind, byte[]? data = null)
        {
            lock (_SyncRoot)
            {
                OpaqueReferenceNode parent = _Nodes[parentId];
                OpaqueReferenceNode node = CreateNodeUnlocked(kind);
                node.Data = data ?? Array.Empty<byte>();
                node.Mode = kind == NfsPathKind.Directory ? 0x1FFU : 0x1B6U;
                LinkUnlocked(parent, name, node);
                return node.Id;
            }
        }

        /// <summary>
        /// Returns the identifier linked under <paramref name="name"/> in <paramref name="parentId"/>, or null.
        /// </summary>
        internal string? FindChild(string parentId, string name)
        {
            lock (_SyncRoot)
            {
                return _Nodes.TryGetValue(parentId, out OpaqueReferenceNode? parent) && parent.Children.TryGetValue(name, out OpaqueReferenceLink? link)
                    ? link.ChildId
                    : null;
            }
        }

        /// <summary>
        /// Returns a copy of an object's data, or null when the object no longer exists.
        /// </summary>
        internal byte[]? GetData(string id)
        {
            lock (_SyncRoot)
            {
                return _Nodes.TryGetValue(id, out OpaqueReferenceNode? node) ? node.Data.AsSpan().ToArray() : null;
            }
        }

        /// <summary>
        /// Reports whether an object still exists (linked, or unlinked but retained).
        /// </summary>
        internal bool Exists(string id)
        {
            lock (_SyncRoot)
            {
                return _Nodes.ContainsKey(id);
            }
        }

        /// <summary>
        /// Changes a directory's cookie verifier so cookies handed out before are stale.
        /// </summary>
        internal void InvalidateCookies(string directoryId)
        {
            lock (_SyncRoot)
            {
                _Nodes[directoryId].CookieVerifier++;
            }
        }

        public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                return Task.FromResult(new NfsGetPathInfoResponse(GetPathInfoUnlocked(request.SourcePath)));
            }
        }

        public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.DirectorySourcePath);
                if (!_Nodes.TryGetValue(request.DirectorySourcePath, out OpaqueReferenceNode? directory)
                    || !directory.Children.TryGetValue(request.EntryName, out OpaqueReferenceLink? link))
                {
                    return Task.FromResult(new NfsLookupPathResponse(new NfsPathInfo(AbsentId)));
                }

                return Task.FromResult(new NfsLookupPathResponse(GetPathInfoUnlocked(link.ChildId)));
            }
        }

        public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.DirectorySourcePath);
                OpaqueReferenceNode directory = GetDirectoryUnlocked(request.DirectorySourcePath);
                List<NfsDirectoryEntryInfo> entries = new List<NfsDirectoryEntryInfo>();
                foreach (OpaqueReferenceLink link in directory.ChildrenByCookie.Values)
                {
                    entries.Add(new NfsDirectoryEntryInfo(link.Name, GetPathInfoUnlocked(link.ChildId)));
                }

                return Task.FromResult(new NfsReadDirectoryResponse(entries));
            }
        }

        public Task<NfsReadDirectoryPageResponse> ReadDirectoryPageAsync(NfsReadDirectoryPageRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.DirectorySourcePath);
                OpaqueReferenceNode directory = GetDirectoryUnlocked(request.DirectorySourcePath);
                if (request.Cookie != 0UL)
                {
                    if (request.CookieVerifier != directory.CookieVerifier)
                    {
                        return Task.FromResult(NfsReadDirectoryPageResponse.StaleCookieVerifier());
                    }

                    if (request.Cookie < NfsDirectoryPageEntry.MinimumCookie || request.Cookie >= directory.NextCookie)
                    {
                        return Task.FromResult(NfsReadDirectoryPageResponse.InvalidCookie());
                    }
                }

                List<NfsDirectoryPageEntry> entries = new List<NfsDirectoryPageEntry>();
                bool endOfDirectory = true;
                foreach (KeyValuePair<ulong, OpaqueReferenceLink> entry in directory.ChildrenByCookie)
                {
                    if (entry.Key <= request.Cookie)
                    {
                        continue;
                    }

                    if (entries.Count >= request.MaximumEntryCount)
                    {
                        endOfDirectory = false;
                        break;
                    }

                    entries.Add(new NfsDirectoryPageEntry(entry.Value.Name, GetPathInfoUnlocked(entry.Value.ChildId), entry.Key));
                }

                return Task.FromResult(new NfsReadDirectoryPageResponse(entries, endOfDirectory, directory.CookieVerifier));
            }
        }

        public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                if (!_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node) || node.Kind != NfsPathKind.File)
                {
                    return Task.FromResult(new NfsReadFileResponse(Array.Empty<byte>(), endOfFile: true, found: false));
                }

                if (request.Offset >= (ulong)node.Data.Length)
                {
                    return Task.FromResult(new NfsReadFileResponse(Array.Empty<byte>(), endOfFile: true));
                }

                int start = (int)request.Offset;
                int count = (int)Math.Min((long)request.Count, node.Data.Length - start);
                byte[] data = node.Data.AsSpan(start, count).ToArray();
                node.AccessTimeUtc = NextTimeUnlocked();
                return Task.FromResult(new NfsReadFileResponse(data, start + count >= node.Data.Length));
            }
        }

        public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                NfsPathInfo pathInfo = GetPathInfoUnlocked(request.SourcePath);
                string target = _Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node) ? node.SymbolicLinkTarget : string.Empty;
                return Task.FromResult(new NfsReadSymbolicLinkResponse(pathInfo, target));
            }
        }

        public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                _WriteCallers.Add(request.Caller);
                if (request.Caller?.Uid == DeniedUserId)
                {
                    throw new UnauthorizedAccessException("Writes from uid " + DeniedUserId + " are refused by this host.");
                }

                if (!_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node) || node.Kind != NfsPathKind.File)
                {
                    return Task.FromResult(new NfsWriteFileResponse(GetPathInfoUnlocked(request.SourcePath), 0U, request.Stability));
                }

                byte[] data = request.Data.ToArray();
                long end = checked((long)request.Offset + data.Length);
                if (end > node.Data.Length)
                {
                    byte[] grown = new byte[end];
                    node.Data.CopyTo(grown, 0);
                    node.Data = grown;
                }

                data.CopyTo(node.Data, (int)request.Offset);
                TouchUnlocked(node);
                return Task.FromResult(new NfsWriteFileResponse(GetPathInfoUnlocked(node.Id), (uint)data.Length, request.Stability));
            }
        }

        public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                return Task.FromResult(new NfsCommitFileResponse(GetPathInfoUnlocked(request.SourcePath)));
            }
        }

        public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.ParentDirectorySourcePath);
                OpaqueReferenceNode parent = GetDirectoryUnlocked(request.ParentDirectorySourcePath);
                if (parent.Children.TryGetValue(request.EntryName, out OpaqueReferenceLink? existing))
                {
                    if (request.FailIfExists)
                    {
                        throw new IOException("The entry '" + request.EntryName + "' already exists.");
                    }

                    return Task.FromResult(new NfsCreatePathResponse(GetPathInfoUnlocked(existing.ChildId), createdNew: false));
                }

                OpaqueReferenceNode node = CreateNodeUnlocked(request.PathKind);
                node.Mode = request.PathKind == NfsPathKind.Directory ? 0x1FFU : 0x1B6U;
                LinkUnlocked(parent, request.EntryName, node);
                return Task.FromResult(new NfsCreatePathResponse(GetPathInfoUnlocked(node.Id), createdNew: true));
            }
        }

        public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.ParentDirectorySourcePath);
                OpaqueReferenceNode parent = GetDirectoryUnlocked(request.ParentDirectorySourcePath);
                if (parent.Children.ContainsKey(request.EntryName))
                {
                    throw new IOException("The entry '" + request.EntryName + "' already exists.");
                }

                OpaqueReferenceNode node = CreateNodeUnlocked(NfsPathKind.SymbolicLink);
                node.SymbolicLinkTarget = request.TargetPath;
                LinkUnlocked(parent, request.EntryName, node);
                return Task.FromResult(new NfsCreateSymbolicLinkResponse(GetPathInfoUnlocked(node.Id), createdNew: true));
            }
        }

        public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            throw new NotSupportedException("The reference file system does not support hard links.");
        }

        public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.ParentDirectorySourcePath);
                OpaqueReferenceNode parent = GetDirectoryUnlocked(request.ParentDirectorySourcePath);
                if (!parent.Children.TryGetValue(request.EntryName, out OpaqueReferenceLink? link))
                {
                    throw new FileNotFoundException("The entry does not exist.", request.EntryName);
                }

                OpaqueReferenceNode node = _Nodes[link.ChildId];
                if (node.Kind == NfsPathKind.Directory && node.Children.Count > 0)
                {
                    throw new IOException("The directory is not empty.");
                }

                UnlinkUnlocked(parent, link);
                return Task.FromResult(new NfsDeletePathResponse(new NfsPathInfo(node.Id)));
            }
        }

        public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourceParentDirectorySourcePath);
                NoteSourceIdUnlocked(request.DestinationParentDirectorySourcePath);
                OpaqueReferenceNode sourceParent = GetDirectoryUnlocked(request.SourceParentDirectorySourcePath);
                OpaqueReferenceNode destinationParent = GetDirectoryUnlocked(request.DestinationParentDirectorySourcePath);
                if (!sourceParent.Children.TryGetValue(request.SourceEntryName, out OpaqueReferenceLink? sourceLink))
                {
                    throw new FileNotFoundException("The source entry does not exist.", request.SourceEntryName);
                }

                OpaqueReferenceNode node = _Nodes[sourceLink.ChildId];
                bool replaced = false;
                if (destinationParent.Children.TryGetValue(request.DestinationEntryName, out OpaqueReferenceLink? destinationLink))
                {
                    if (string.Equals(destinationLink.ChildId, node.Id, StringComparison.Ordinal))
                    {
                        NfsPathInfo same = GetPathInfoUnlocked(node.Id);
                        return Task.FromResult(new NfsRenamePathResponse(same, same, false));
                    }

                    if (!request.ReplaceExistingDestination)
                    {
                        throw new IOException("The destination entry already exists.");
                    }

                    UnlinkUnlocked(destinationParent, destinationLink);
                    replaced = true;
                }

                sourceParent.Children.Remove(sourceLink.Name);
                sourceParent.ChildrenByCookie.Remove(sourceLink.Cookie);
                TouchUnlocked(sourceParent);
                LinkUnlocked(destinationParent, request.DestinationEntryName, node);
                NfsPathInfo moved = GetPathInfoUnlocked(node.Id);
                return Task.FromResult(new NfsRenamePathResponse(new NfsPathInfo(AbsentId), moved, replaced));
            }
        }

        public Task<NfsSetAttributesResponse> SetAttributesAsync(NfsSetAttributesRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                if (!_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node))
                {
                    throw new FileNotFoundException("The object does not exist.", request.SourcePath);
                }

                if (request.Size.HasValue)
                {
                    if (node.Kind != NfsPathKind.File)
                    {
                        throw new ArgumentException("Only files have a size to change.", nameof(request));
                    }

                    if (request.Caller?.Uid == DeniedUserId)
                    {
                        throw new UnauthorizedAccessException("Size changes from uid " + DeniedUserId + " are refused by this host.");
                    }

                    byte[] resized = new byte[checked((int)request.Size.Value)];
                    Array.Copy(node.Data, resized, Math.Min(node.Data.Length, resized.Length));
                    node.Data = resized;
                }

                if (request.Mode.HasValue)
                {
                    node.Mode = request.Mode.Value & 0xFFFU;
                }

                if (request.AccessTimeUtc.HasValue)
                {
                    node.AccessTimeUtc = request.AccessTimeUtc.Value;
                }

                if (request.ModificationTimeUtc.HasValue)
                {
                    node.ModificationTimeUtc = request.ModificationTimeUtc.Value;
                }

                node.ChangeTimeUtc = NextTimeUnlocked();
                return Task.FromResult(new NfsSetAttributesResponse(GetPathInfoUnlocked(node.Id)));
            }
        }

        public Task<NfsGetParentResponse> GetParentAsync(NfsGetParentRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.ExportSourcePath);
                NoteSourceIdUnlocked(request.SourcePath);
                if (!_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node)
                    || !node.IsLinked
                    || node.ParentId is null
                    || string.Equals(node.Id, request.ExportSourcePath, StringComparison.Ordinal))
                {
                    return Task.FromResult(new NfsGetParentResponse(null));
                }

                return Task.FromResult(new NfsGetParentResponse(GetPathInfoUnlocked(node.ParentId)));
            }
        }

        public Task<NfsCheckExportMembershipResponse> CheckExportMembershipAsync(NfsCheckExportMembershipRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.ExportSourcePath);
                NoteSourceIdUnlocked(request.SourcePath);
                HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
                string? current = request.SourcePath;
                while (current is not null && visited.Add(current))
                {
                    if (string.Equals(current, request.ExportSourcePath, StringComparison.Ordinal))
                    {
                        return Task.FromResult(new NfsCheckExportMembershipResponse(true));
                    }

                    current = _Nodes.TryGetValue(current, out OpaqueReferenceNode? node) && node.IsLinked ? node.ParentId : null;
                }

                return Task.FromResult(new NfsCheckExportMembershipResponse(false));
            }
        }

        public Task<NfsObjectReferenceResponse> RetainObjectAsync(NfsObjectReferenceRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                _ReferenceEvents.Add("retain:" + request.SourcePath);
                if (_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node))
                {
                    node.RetainCount++;
                }

                return Task.FromResult(NfsObjectReferenceResponse.Acknowledged);
            }
        }

        public Task<NfsObjectReferenceResponse> ReleaseObjectAsync(NfsObjectReferenceRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.SourcePath);
                _ReferenceEvents.Add("release:" + request.SourcePath);
                if (_Nodes.TryGetValue(request.SourcePath, out OpaqueReferenceNode? node))
                {
                    node.RetainCount = Math.Max(0, node.RetainCount - 1);
                    if (node.RetainCount == 0 && !node.IsLinked)
                    {
                        _Nodes.Remove(node.Id);
                    }
                }

                return Task.FromResult(NfsObjectReferenceResponse.Acknowledged);
            }
        }

        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.CancellationToken.ThrowIfCancellationRequested();
            lock (_SyncRoot)
            {
                NoteSourceIdUnlocked(request.Target.SourcePath);
            }

            return _LockManager.ProcessAsync(request);
        }

        private OpaqueReferenceNode CreateNodeUnlocked(NfsPathKind kind)
        {
            string id = "n:" + _NextId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _NextId++;
            OpaqueReferenceNode node = new OpaqueReferenceNode(id, kind, NextTimeUnlocked());
            _Nodes.Add(id, node);
            _IssuedIds.Add(id);
            return node;
        }

        private void LinkUnlocked(OpaqueReferenceNode parent, string name, OpaqueReferenceNode node)
        {
            OpaqueReferenceLink link = new OpaqueReferenceLink(name, node.Id, parent.NextCookie);
            parent.NextCookie++;
            parent.Children.Add(name, link);
            parent.ChildrenByCookie.Add(link.Cookie, link);
            node.ParentId = parent.Id;
            node.Name = name;
            node.IsLinked = true;
            TouchUnlocked(parent);
            node.ChangeTimeUtc = NextTimeUnlocked();
        }

        private void UnlinkUnlocked(OpaqueReferenceNode parent, OpaqueReferenceLink link)
        {
            parent.Children.Remove(link.Name);
            parent.ChildrenByCookie.Remove(link.Cookie);
            TouchUnlocked(parent);
            OpaqueReferenceNode node = _Nodes[link.ChildId];
            node.IsLinked = false;
            node.ParentId = null;
            node.Name = null;
            node.ChangeTimeUtc = NextTimeUnlocked();
            if (node.RetainCount == 0)
            {
                _Nodes.Remove(node.Id);
            }
        }

        private OpaqueReferenceNode GetDirectoryUnlocked(string id)
        {
            if (!_Nodes.TryGetValue(id, out OpaqueReferenceNode? node))
            {
                throw new DirectoryNotFoundException("The directory '" + id + "' does not exist.");
            }

            if (node.Kind != NfsPathKind.Directory)
            {
                throw new IOException("The object '" + id + "' is not a directory.");
            }

            return node;
        }

        private NfsPathInfo GetPathInfoUnlocked(string id)
        {
            if (!_Nodes.TryGetValue(id, out OpaqueReferenceNode? node))
            {
                return new NfsPathInfo(id);
            }

            ulong length = node.Kind switch
            {
                NfsPathKind.File => (ulong)node.Data.Length,
                NfsPathKind.SymbolicLink => (ulong)node.SymbolicLinkTarget.Length,
                _ => 0UL,
            };
            return new NfsPathInfo(
                node.Id,
                node.Kind,
                length,
                node.AccessTimeUtc,
                node.ModificationTimeUtc,
                node.ChangeTimeUtc,
                node.Mode,
                new NfsFileHandleIdentity(IdentityScheme, node.Id));
        }

        private void NoteSourceIdUnlocked(string sourceId)
        {
            if (!_IssuedIds.Contains(sourceId))
            {
                _UnknownSourceIds.Add(sourceId);
            }
        }

        private void TouchUnlocked(OpaqueReferenceNode node)
        {
            DateTimeOffset now = NextTimeUnlocked();
            node.ModificationTimeUtc = now;
            node.ChangeTimeUtc = now;
        }

        private DateTimeOffset NextTimeUnlocked()
        {
            _ClockTicks += TimeSpan.TicksPerMillisecond;
            return new DateTimeOffset(_ClockTicks, TimeSpan.Zero);
        }
    }
}
