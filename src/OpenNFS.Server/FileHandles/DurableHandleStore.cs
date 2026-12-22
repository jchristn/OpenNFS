namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>
    /// The state behind <see cref="DurableFileHandleProvider"/>: a tree of namespace nodes (each a parent id and a name)
    /// and the handles that name them, in an append-only log with an on-disk hash index. A handle names a node, not a
    /// path, so a rename moves one node and every handle under it follows; a removal drops the node, so its handles and
    /// those under it become stale and are never reused. Not thread safe; the provider serializes calls.
    /// </summary>
    internal sealed class DurableHandleStore : IDisposable
    {
        internal const string LogFileName = "handles.log";
        internal const string IndexFileName = "handles.idx";
        internal const string LockFileName = "handles.lock";

        private const string CompactSuffix = ".compact";
        private const string GrowSuffix = ".grow";
        private const ulong RootNodeId = 0UL;
        internal const int DefaultCacheCapacity = 4096;
        internal const long DefaultCompactionMinimumRecords = 65536;

        private const int MaximumDepth = 4096;
        private const long CompactionFactor = 2;
        private const long DeadRecordsPerRemoval = 2;
        private const int SlotsPerLiveRecord = 2;
        private const int CompactionBatchRecords = 1024;
        private const int EstimatedRecordBytes = 48;
        private const int CacheCount = 4;

        private readonly string _Directory;
        private readonly FileStream _Lock;
        private readonly DurableHandleCache<DurableHandleEntry?> _Nodes;
        private readonly DurableHandleCache<DurableHandleEntry?> _Handles;
        private readonly DurableHandleCache<ulong> _Children;
        private readonly DurableHandleCache<ulong> _Reverse;
        private readonly int _CacheCapacity;
        private readonly long _CompactionMinimumRecords;
        private DurableHandleLog _Log;
        private DurableHandleIndex _Index;
        private bool _Dirty;
        private bool _Disposed;

        private DurableHandleStore(string directory, FileStream lockFile, DurableHandleLog log, DurableHandleIndex index, int cacheCapacity, long compactionMinimumRecords)
        {
            _CacheCapacity = cacheCapacity;
            _CompactionMinimumRecords = compactionMinimumRecords;
            _Nodes = new DurableHandleCache<DurableHandleEntry?>(cacheCapacity);
            _Handles = new DurableHandleCache<DurableHandleEntry?>(cacheCapacity);
            _Children = new DurableHandleCache<ulong>(cacheCapacity);
            _Reverse = new DurableHandleCache<ulong>(cacheCapacity);
            _Directory = directory;
            _Lock = lockFile;
            _Log = log;
            _Index = index;
        }

        internal long LogLength => _Log.Length;

        internal long RecordCount => _Index.RecordCount;

        internal long IndexCapacity => _Index.Capacity;

        internal int CachedEntries => _Nodes.Count + _Handles.Count + _Children.Count + _Reverse.Count;

        internal int MaximumCachedEntries => _CacheCapacity * CacheCount;

        internal long CompactionCount { get; private set; }

        internal static DurableHandleStore Open(string directory, int cacheCapacity, long compactionMinimumRecords)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            ArgumentOutOfRangeException.ThrowIfLessThan(cacheCapacity, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(compactionMinimumRecords, 1L);
            Directory.CreateDirectory(directory);
            FileStream lockFile;
            try
            {
                lockFile = new FileStream(Path.Combine(directory, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception)
            {
                throw new InvalidOperationException("The filehandle state directory '" + directory + "' is in use by another provider or process.", exception);
            }

            try
            {
                DeleteIfExists(Path.Combine(directory, LogFileName + CompactSuffix));
                DeleteIfExists(Path.Combine(directory, IndexFileName + GrowSuffix));
                string logPath = Path.Combine(directory, LogFileName);
                DurableHandleLog log = File.Exists(logPath) ? DurableHandleLog.Open(logPath) : DurableHandleLog.Create(logPath);
                DurableHandleIndex? index = DurableHandleIndex.TryOpen(Path.Combine(directory, IndexFileName));
                bool usable = index is not null && index.Clean && index.LogId == log.LogId && index.CoveredLogLength == log.Length;
                DurableHandleStore store = new DurableHandleStore(directory, lockFile, log, usable ? index! : CreateIndex(directory, index, log), cacheCapacity, compactionMinimumRecords);
                if (!usable)
                {
                    store.Rebuild();
                }

                store.CompactIfWorthwhile();
                return store;
            }
            catch
            {
                lockFile.Dispose();
                throw;
            }
        }

        internal ulong GetOrCreateHandle(string exportPath, string sourcePath, string identityScheme, string identityValue)
        {
            ThrowIfDisposed();
            List<DurableHandleRecord> pending = new List<DurableHandleRecord>();
            ulong nodeId = ResolveOrCreate(DurableHandlePath.Parse(sourcePath), pending);
            if (pending.Count == 0)
            {
                ulong? existing = FindReverse(exportPath, nodeId, identityScheme, identityValue);
                if (existing.HasValue)
                {
                    return existing.Value;
                }
            }

            ulong handleId = _Index.NextHandleId;
            _Index.NextHandleId = handleId + 1;
            pending.Add(DurableHandleRecord.Handle(handleId, nodeId, exportPath, identityScheme, identityValue));
            Commit(pending);
            return handleId;
        }

        internal NfsFileHandleTarget? Resolve(ulong handleId)
        {
            ThrowIfDisposed();
            DurableHandleEntry? handle = ReadHandle(handleId);
            if (handle is null)
            {
                return null;
            }

            string? path = BuildPath(handle.Record.NodeId);
            if (path is null)
            {
                return null;
            }

            NfsFileHandleIdentity? identity = handle.Record.IdentityScheme.Length == 0 && handle.Record.IdentityValue.Length == 0
                ? null
                : new NfsFileHandleIdentity(handle.Record.IdentityScheme, handle.Record.IdentityValue);
            return new NfsFileHandleTarget(handle.Record.ExportPath, path, identity);
        }

        internal void Renamed(string sourcePath, string destinationPath)
        {
            ThrowIfDisposed();
            List<DurableHandlePathSegment> destination = DurableHandlePath.Parse(destinationPath);
            ulong? sourceNode = FindNode(DurableHandlePath.Parse(sourcePath));
            ulong? destinationNode = FindNode(destination);
            if (sourceNode.HasValue && destinationNode.HasValue && sourceNode.Value == destinationNode.Value)
            {
                return;
            }

            List<DurableHandleRecord> pending = new List<DurableHandleRecord>();
            if (destinationNode.HasValue)
            {
                // RFC 7530 16.26.4 / RFC 8881 18.26.4: a rename over an existing name replaces that object; its handles
                // become stale.
                pending.Add(DurableHandleRecord.NodeRemoved(destinationNode.Value));
                ForgetNode(destinationNode.Value);
            }

            if (sourceNode.HasValue)
            {
                List<DurableHandlePathSegment> parentSegments = destination.GetRange(0, destination.Count - 1);
                ulong parentId = parentSegments.Count == 0 ? RootNodeId : ResolveOrCreate(parentSegments, pending);
                DurableHandlePathSegment last = destination[destination.Count - 1];
                pending.Add(DurableHandleRecord.Node(sourceNode.Value, parentId, last.Separator, last.Name));
            }

            if (pending.Count > 0)
            {
                Commit(pending);
            }
        }

        internal void Removed(string sourcePath)
        {
            ThrowIfDisposed();
            ulong? node = FindNode(DurableHandlePath.Parse(sourcePath));
            if (!node.HasValue)
            {
                return;
            }

            ForgetNode(node.Value);
            Commit(new List<DurableHandleRecord> { DurableHandleRecord.NodeRemoved(node.Value) });
        }

        public void Dispose()
        {
            if (_Disposed)
            {
                return;
            }

            _Disposed = true;
            try
            {
                if (_Dirty)
                {
                    _Index.Flush();
                    _Index.CoveredLogLength = _Log.Length;
                    _Index.Clean = true;
                    _Index.WriteHeader(flush: true);
                }
            }
            finally
            {
                _Index.Dispose();
                _Log.Dispose();
                _Lock.Dispose();
            }
        }

        private static DurableHandleIndex CreateIndex(string directory, DurableHandleIndex? stale, DurableHandleLog log)
        {
            stale?.Dispose();
            long estimate = Math.Max(DurableHandleIndex.MinimumCapacity, (log.Length / EstimatedRecordBytes) * SlotsPerLiveRecord * 2);
            return DurableHandleIndex.Create(Path.Combine(directory, IndexFileName), estimate, log.LogId);
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static ulong Hash(string key)
        {
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
            return BinaryPrimitives.ReadUInt64BigEndian(digest);
        }

        private static string NodeKey(ulong nodeId)
        {
            return "n:" + nodeId.ToString(CultureInfo.InvariantCulture);
        }

        private static string ChildKey(ulong parentId, string name)
        {
            return "c:" + parentId.ToString(CultureInfo.InvariantCulture) + "/" + name;
        }

        private static string HandleKey(ulong handleId)
        {
            return "h:" + handleId.ToString(CultureInfo.InvariantCulture);
        }

        private static string ReverseKey(string exportPath, ulong nodeId, string identityScheme, string identityValue)
        {
            return string.Concat(
                "r:",
                nodeId.ToString(CultureInfo.InvariantCulture),
                "|",
                exportPath.Length.ToString(CultureInfo.InvariantCulture),
                ":",
                exportPath,
                "|",
                identityScheme.Length.ToString(CultureInfo.InvariantCulture),
                ":",
                identityScheme,
                "|",
                identityValue);
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(_Disposed, this);
        }

        private ulong ResolveOrCreate(List<DurableHandlePathSegment> segments, List<DurableHandleRecord> pending)
        {
            ulong parentId = RootNodeId;
            bool creating = false;
            for (int index = 0; index < segments.Count; index++)
            {
                DurableHandlePathSegment segment = segments[index];
                ulong? child = creating ? null : FindChild(parentId, segment.Name);
                if (child.HasValue)
                {
                    parentId = child.Value;
                    continue;
                }

                creating = true;
                ulong nodeId = _Index.NextNodeId;
                _Index.NextNodeId = nodeId + 1;
                pending.Add(DurableHandleRecord.Node(nodeId, parentId, segment.Separator, segment.Name));
                parentId = nodeId;
            }

            return parentId;
        }

        private ulong? FindNode(List<DurableHandlePathSegment> segments)
        {
            ulong parentId = RootNodeId;
            for (int index = 0; index < segments.Count; index++)
            {
                ulong? child = FindChild(parentId, segments[index].Name);
                if (!child.HasValue)
                {
                    return null;
                }

                parentId = child.Value;
            }

            return parentId;
        }

        private ulong? FindChild(ulong parentId, string name)
        {
            string key = ChildKey(parentId, name);
            if (_Children.TryGet(key, out ulong cached))
            {
                return cached;
            }

            DurableHandleEntry? found = null;
            long offset = _Index.Find(Hash(key), candidate =>
            {
                DurableHandleRecord record = _Log.Read(candidate);
                if (record.Kind == DurableHandleRecordKind.Node && record.ParentId == parentId && string.Equals(record.Name, name, StringComparison.Ordinal))
                {
                    found = new DurableHandleEntry(record, candidate);
                    return true;
                }

                return false;
            });
            if (offset < 0 || found is null)
            {
                return null;
            }

            DurableHandleEntry? current = ReadNode(found.Record.NodeId);
            if (current is null || current.Offset != found.Offset)
            {
                return null;
            }

            _Children.Set(key, found.Record.NodeId);
            return found.Record.NodeId;
        }

        private DurableHandleEntry? ReadNode(ulong nodeId)
        {
            string key = NodeKey(nodeId);
            if (_Nodes.TryGet(key, out DurableHandleEntry? cached))
            {
                return cached;
            }

            DurableHandleEntry? found = null;
            _ = _Index.Find(Hash(key), candidate =>
            {
                DurableHandleRecord record = _Log.Read(candidate);
                if (record.Kind == DurableHandleRecordKind.Node && record.NodeId == nodeId)
                {
                    found = new DurableHandleEntry(record, candidate);
                    return true;
                }

                return false;
            });
            _Nodes.Set(key, found);
            return found;
        }

        private DurableHandleEntry? ReadHandle(ulong handleId)
        {
            string key = HandleKey(handleId);
            if (_Handles.TryGet(key, out DurableHandleEntry? cached))
            {
                return cached;
            }

            DurableHandleEntry? found = null;
            _ = _Index.Find(Hash(key), candidate =>
            {
                DurableHandleRecord record = _Log.Read(candidate);
                if (record.Kind == DurableHandleRecordKind.Handle && record.HandleId == handleId)
                {
                    found = new DurableHandleEntry(record, candidate);
                    return true;
                }

                return false;
            });
            _Handles.Set(key, found);
            return found;
        }

        private ulong? FindReverse(string exportPath, ulong nodeId, string identityScheme, string identityValue)
        {
            string key = ReverseKey(exportPath, nodeId, identityScheme, identityValue);
            if (_Reverse.TryGet(key, out ulong cached))
            {
                return cached;
            }

            ulong? found = null;
            _ = _Index.Find(Hash(key), candidate =>
            {
                DurableHandleRecord record = _Log.Read(candidate);
                if (IsReverseMatch(record, exportPath, nodeId, identityScheme, identityValue))
                {
                    found = record.HandleId;
                    return true;
                }

                return false;
            });
            if (found.HasValue)
            {
                _Reverse.Set(key, found.Value);
            }

            return found;
        }

        private static bool IsReverseMatch(DurableHandleRecord record, string exportPath, ulong nodeId, string identityScheme, string identityValue)
        {
            return record.Kind == DurableHandleRecordKind.Handle
                && record.NodeId == nodeId
                && string.Equals(record.ExportPath, exportPath, StringComparison.Ordinal)
                && string.Equals(record.IdentityScheme, identityScheme, StringComparison.Ordinal)
                && string.Equals(record.IdentityValue, identityValue, StringComparison.Ordinal);
        }

        private string? BuildPath(ulong nodeId)
        {
            List<DurableHandlePathSegment> segments = new List<DurableHandlePathSegment>();
            ulong current = nodeId;
            while (current != RootNodeId)
            {
                if (segments.Count >= MaximumDepth)
                {
                    return null;
                }

                DurableHandleEntry? node = ReadNode(current);
                if (node is null)
                {
                    return null;
                }

                segments.Add(new DurableHandlePathSegment(node.Record.Separator, node.Record.Name));
                current = node.Record.ParentId;
            }

            segments.Reverse();
            return DurableHandlePath.Join(segments);
        }

        private void ForgetNode(ulong nodeId)
        {
            DurableHandleEntry? node = ReadNode(nodeId);
            if (node is not null)
            {
                _Children.Remove(ChildKey(node.Record.ParentId, node.Record.Name));
            }

            _Nodes.Remove(NodeKey(nodeId));
        }

        private void Commit(List<DurableHandleRecord> records)
        {
            if (!_Dirty)
            {
                // A crash from here on leaves the index marked unclean, so the next open rebuilds it from the log.
                _Index.Clean = false;
                _Index.WriteHeader(flush: true);
                _Dirty = true;
            }

            List<long> offsets = _Log.Append(records);
            for (int index = 0; index < records.Count; index++)
            {
                Apply(records[index], offsets[index]);
            }

            _Index.CoveredLogLength = _Log.Length;
            CompactIfWorthwhile();
        }

        private void Apply(DurableHandleRecord record, long offset)
        {
            _Index.RecordCount++;
            switch (record.Kind)
            {
                case DurableHandleRecordKind.Node:
                    ApplyNode(record, offset);
                    break;
                case DurableHandleRecordKind.NodeRemoved:
                    ApplyNodeRemoved(record.NodeId);
                    break;
                case DurableHandleRecordKind.Handle:
                    ApplyHandle(record, offset);
                    break;
                case DurableHandleRecordKind.Counters:
                    _Index.NextNodeId = Math.Max(_Index.NextNodeId, record.NodeId);
                    _Index.NextHandleId = Math.Max(_Index.NextHandleId, record.HandleId);
                    break;
                default:
                    throw new InvalidDataException("Unknown durable filehandle record kind " + record.Kind + ".");
            }
        }

        private void ApplyNode(DurableHandleRecord record, long offset)
        {
            _Index.NextNodeId = Math.Max(_Index.NextNodeId, record.NodeId + 1);
            DurableHandleEntry? previous = ReadNode(record.NodeId);
            if (previous is not null)
            {
                RemoveChildSlot(previous);
                _Index.DeadRecordCount++;
            }

            // A different node still holding this name is replaced: drop it so two nodes never share one path.
            ulong? occupant = FindChild(record.ParentId, record.Name);
            if (occupant.HasValue && occupant.Value != record.NodeId)
            {
                // No removal record was written for the occupant, so only its node record is dead.
                ApplyNodeRemoved(occupant.Value);
                _Index.DeadRecordCount--;
            }

            GrowIfNeeded();
            _Index.Set(Hash(NodeKey(record.NodeId)), offset, candidate => IsNodeRecord(candidate, record.NodeId));
            GrowIfNeeded();
            _Index.Set(Hash(ChildKey(record.ParentId, record.Name)), offset, candidate => IsChildRecord(candidate, record.ParentId, record.Name));
            DurableHandleEntry entry = new DurableHandleEntry(record, offset);
            _Nodes.Set(NodeKey(record.NodeId), entry);
            _Children.Set(ChildKey(record.ParentId, record.Name), record.NodeId);
        }

        private void ApplyNodeRemoved(ulong nodeId)
        {
            DurableHandleEntry? previous = ReadNode(nodeId);
            if (previous is null)
            {
                return;
            }

            RemoveChildSlot(previous);
            _ = _Index.Remove(Hash(NodeKey(nodeId)), candidate => IsNodeRecord(candidate, nodeId));

            // The node record and its removal are dead; handle records that named the node are dead too but are not
            // counted, so the estimate errs towards compacting later, never towards dropping a live record.
            _Index.DeadRecordCount += DeadRecordsPerRemoval;
            _Nodes.Remove(NodeKey(nodeId));
        }

        private void RemoveChildSlot(DurableHandleEntry node)
        {
            string key = ChildKey(node.Record.ParentId, node.Record.Name);
            _ = _Index.Remove(Hash(key), candidate => candidate == node.Offset);
            _Children.Remove(key);
        }

        private void ApplyHandle(DurableHandleRecord record, long offset)
        {
            _Index.NextHandleId = Math.Max(_Index.NextHandleId, record.HandleId + 1);
            GrowIfNeeded();
            _Index.Set(Hash(HandleKey(record.HandleId)), offset, candidate => IsHandleRecord(candidate, record.HandleId));
            GrowIfNeeded();
            _Index.Set(
                Hash(ReverseKey(record.ExportPath, record.NodeId, record.IdentityScheme, record.IdentityValue)),
                offset,
                candidate => IsReverseMatch(_Log.Read(candidate), record.ExportPath, record.NodeId, record.IdentityScheme, record.IdentityValue));
            _Handles.Set(HandleKey(record.HandleId), new DurableHandleEntry(record, offset));
            _Reverse.Set(ReverseKey(record.ExportPath, record.NodeId, record.IdentityScheme, record.IdentityValue), record.HandleId);
        }

        private bool IsNodeRecord(long offset, ulong nodeId)
        {
            DurableHandleRecord record = _Log.Read(offset);
            return record.Kind == DurableHandleRecordKind.Node && record.NodeId == nodeId;
        }

        private bool IsChildRecord(long offset, ulong parentId, string name)
        {
            DurableHandleRecord record = _Log.Read(offset);
            return record.Kind == DurableHandleRecordKind.Node && record.ParentId == parentId && string.Equals(record.Name, name, StringComparison.Ordinal);
        }

        private bool IsHandleRecord(long offset, ulong handleId)
        {
            DurableHandleRecord record = _Log.Read(offset);
            return record.Kind == DurableHandleRecordKind.Handle && record.HandleId == handleId;
        }

        private void GrowIfNeeded()
        {
            if (!_Index.NeedsGrowth)
            {
                return;
            }

            string indexPath = Path.Combine(_Directory, IndexFileName);
            string growPath = indexPath + GrowSuffix;
            long capacity = Math.Max(_Index.Capacity, _Index.Used * SlotsPerLiveRecord * 2);
            using (DurableHandleIndex grown = DurableHandleIndex.Create(growPath, capacity, _Index.LogId))
            {
                grown.NextNodeId = _Index.NextNodeId;
                grown.NextHandleId = _Index.NextHandleId;
                grown.RecordCount = _Index.RecordCount;
                grown.DeadRecordCount = _Index.DeadRecordCount;
                grown.CoveredLogLength = _Index.CoveredLogLength;
                grown.Clean = false;
                foreach (KeyValuePair<ulong, long> slot in _Index.LiveSlots())
                {
                    grown.InsertUnique(slot.Key, slot.Value);
                }

                grown.WriteHeader(flush: false);
                grown.Flush();
            }

            _Index.Dispose();
            File.Move(growPath, indexPath, overwrite: true);
            _Index = DurableHandleIndex.TryOpen(indexPath) ?? throw new InvalidDataException("The grown durable filehandle index could not be opened.");
        }

        private void Rebuild()
        {
            _Dirty = true;
            _Index.Clean = false;
            _Index.WriteHeader(flush: true);
            ClearCaches();
            foreach (KeyValuePair<long, DurableHandleRecord> entry in _Log.ScanAndRepair())
            {
                Apply(entry.Value, entry.Key);
            }

            _Index.CoveredLogLength = _Log.Length;
            _Index.Flush();
        }

        private void ClearCaches()
        {
            _Nodes.Clear();
            _Handles.Clear();
            _Children.Clear();
            _Reverse.Clear();
        }

        private void CompactIfWorthwhile()
        {
            // Compact once the log is large and at least half of it is known to be dead.
            if (_Index.RecordCount < _CompactionMinimumRecords || _Index.DeadRecordCount * CompactionFactor < _Index.RecordCount)
            {
                return;
            }

            Compact();
        }

        /// <summary>
        /// Rewrites the log with only live records (nodes still reachable from the root and handles that name them),
        /// then rebuilds the index from it. The new log is written beside the old one and moved over it, so a crash
        /// leaves either the old log or the new one, never a mix; ids are carried over and never reused.
        /// </summary>
        private void Compact()
        {
            string logPath = Path.Combine(_Directory, LogFileName);
            string compactPath = logPath + CompactSuffix;
            using (DurableHandleLog compacted = DurableHandleLog.Create(compactPath))
            {
                List<DurableHandleRecord> batch = new List<DurableHandleRecord> { DurableHandleRecord.Counters(_Index.NextNodeId, _Index.NextHandleId) };
                foreach (KeyValuePair<ulong, long> slot in _Index.LiveSlots())
                {
                    DurableHandleRecord record = _Log.Read(slot.Value);
                    bool keep = record.Kind switch
                    {
                        DurableHandleRecordKind.Node => slot.Key == Hash(NodeKey(record.NodeId)) && BuildPath(record.NodeId) is not null,
                        DurableHandleRecordKind.Handle => slot.Key == Hash(HandleKey(record.HandleId)) && BuildPath(record.NodeId) is not null,
                        _ => false,
                    };
                    if (!keep)
                    {
                        continue;
                    }

                    batch.Add(record);
                    if (batch.Count >= CompactionBatchRecords)
                    {
                        _ = compacted.Append(batch);
                        batch.Clear();
                    }
                }

                if (batch.Count > 0)
                {
                    _ = compacted.Append(batch);
                }
            }

            _Index.Dispose();
            _Log.Dispose();
            File.Move(compactPath, logPath, overwrite: true);
            _Log = DurableHandleLog.Open(logPath);
            _Index = CreateIndex(_Directory, null, _Log);
            Rebuild();
            CompactionCount++;
        }
    }
}
