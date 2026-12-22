namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using Microsoft.Win32.SafeHandles;

    /// <summary>
    /// The on-disk hash index of the durable filehandle store: an open-addressing table of 64-bit key hashes and log
    /// offsets, so lookups need no in-memory map of every handle. The index is derived from the log; when it is missing,
    /// was not closed cleanly, or belongs to another log, it is rebuilt from the log.
    /// </summary>
    internal sealed class DurableHandleIndex : IDisposable
    {
        internal const long MinimumCapacity = 1024;

        private const int HeaderBytes = 128;
        private const int SlotBytes = 16;
        private const int MagicBytes = 8;
        private const long EmptyOffset = 0;
        private const long DeletedOffset = long.MaxValue;
        private const int MaximumLoadPercent = 60;
        private const int PercentScale = 100;
        private const int LogIdField = 8;
        private const int CapacityField = 16;
        private const int UsedField = 24;
        private const int TombstonesField = 32;
        private const int CoveredLengthField = 40;
        private const int NextNodeIdField = 48;
        private const int NextHandleIdField = 56;
        private const int RecordCountField = 64;
        private const int CleanField = 72;
        private const int DeadRecordCountField = 80;
        private static readonly byte[] _Magic = Encoding.ASCII.GetBytes("ONFSIDX1");

        private readonly SafeFileHandle _File;

        private DurableHandleIndex(SafeFileHandle file, string path)
        {
            _File = file;
            Path = path;
        }

        internal string Path { get; }

        internal ulong LogId { get; set; }

        internal long Capacity { get; private set; }

        internal long Used { get; private set; }

        internal long Tombstones { get; private set; }

        internal long CoveredLogLength { get; set; }

        internal ulong NextNodeId { get; set; }

        internal ulong NextHandleId { get; set; }

        internal long RecordCount { get; set; }

        internal long DeadRecordCount { get; set; }

        internal bool Clean { get; set; }

        internal bool NeedsGrowth => (Used + Tombstones + 1) * PercentScale > Capacity * MaximumLoadPercent;

        internal static DurableHandleIndex Create(string path, long capacity, ulong logId)
        {
            long slots = MinimumCapacity;
            while (slots < capacity)
            {
                slots *= 2;
            }

            SafeFileHandle file = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            RandomAccess.SetLength(file, HeaderBytes + (slots * SlotBytes));
            DurableHandleIndex index = new DurableHandleIndex(file, path)
            {
                LogId = logId,
                Capacity = slots,
                NextNodeId = 1UL,
                NextHandleId = 1UL,
                CoveredLogLength = DurableHandleLog.HeaderBytes,
            };
            index.WriteHeader(flush: false);
            return index;
        }

        internal static DurableHandleIndex? TryOpen(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            byte[] header = new byte[HeaderBytes];
            if (RandomAccess.GetLength(file) < HeaderBytes || RandomAccess.Read(file, header, 0) != HeaderBytes || !header.AsSpan(0, MagicBytes).SequenceEqual(_Magic))
            {
                file.Dispose();
                return null;
            }

            DurableHandleIndex index = new DurableHandleIndex(file, path)
            {
                LogId = ReadField(header, LogIdField),
                Capacity = (long)ReadField(header, CapacityField),
                Used = (long)ReadField(header, UsedField),
                Tombstones = (long)ReadField(header, TombstonesField),
                CoveredLogLength = (long)ReadField(header, CoveredLengthField),
                NextNodeId = ReadField(header, NextNodeIdField),
                NextHandleId = ReadField(header, NextHandleIdField),
                RecordCount = (long)ReadField(header, RecordCountField),
                DeadRecordCount = (long)ReadField(header, DeadRecordCountField),
                Clean = ReadField(header, CleanField) != 0,
            };
            if (index.Capacity < MinimumCapacity || RandomAccess.GetLength(file) != HeaderBytes + (index.Capacity * SlotBytes))
            {
                index.Dispose();
                return null;
            }

            return index;
        }

        internal void WriteHeader(bool flush)
        {
            byte[] header = new byte[HeaderBytes];
            _Magic.CopyTo(header, 0);
            WriteField(header, LogIdField, LogId);
            WriteField(header, CapacityField, (ulong)Capacity);
            WriteField(header, UsedField, (ulong)Used);
            WriteField(header, TombstonesField, (ulong)Tombstones);
            WriteField(header, CoveredLengthField, (ulong)CoveredLogLength);
            WriteField(header, NextNodeIdField, NextNodeId);
            WriteField(header, NextHandleIdField, NextHandleId);
            WriteField(header, RecordCountField, (ulong)RecordCount);
            WriteField(header, DeadRecordCountField, (ulong)DeadRecordCount);
            WriteField(header, CleanField, Clean ? 1UL : 0UL);
            RandomAccess.Write(_File, header, 0);
            if (flush)
            {
                RandomAccess.FlushToDisk(_File);
            }
        }

        internal void Flush()
        {
            RandomAccess.FlushToDisk(_File);
        }

        internal long Find(ulong hash, Func<long, bool> matches)
        {
            ArgumentNullException.ThrowIfNull(matches);
            long slot = FindSlot(hash, matches, out _);
            return slot < 0 ? -1 : ReadSlotOffset(slot);
        }

        internal void Set(ulong hash, long offset, Func<long, bool> matches)
        {
            ArgumentNullException.ThrowIfNull(matches);
            long slot = FindSlot(hash, matches, out long free);
            if (slot >= 0)
            {
                WriteSlot(slot, hash, offset);
                return;
            }

            InsertAt(free, hash, offset);
        }

        internal bool Remove(ulong hash, Func<long, bool> matches)
        {
            ArgumentNullException.ThrowIfNull(matches);
            long slot = FindSlot(hash, matches, out _);
            if (slot < 0)
            {
                return false;
            }

            WriteSlot(slot, hash, DeletedOffset);
            Used--;
            Tombstones++;
            return true;
        }

        internal void InsertUnique(ulong hash, long offset)
        {
            long mask = Capacity - 1;
            long slot = (long)(hash & (ulong)mask);
            for (long probe = 0; probe < Capacity; probe++)
            {
                long current = (slot + probe) & mask;
                long currentOffset = ReadSlotOffset(current);
                if (currentOffset == EmptyOffset || currentOffset == DeletedOffset)
                {
                    InsertAt(current, hash, offset);
                    return;
                }
            }

            throw new InvalidOperationException("The durable filehandle index is full.");
        }

        internal IEnumerable<KeyValuePair<ulong, long>> LiveSlots()
        {
            byte[] slot = new byte[SlotBytes];
            for (long index = 0; index < Capacity; index++)
            {
                RandomAccess.Read(_File, slot, HeaderBytes + (index * SlotBytes));
                long offset = (long)BinaryPrimitives.ReadUInt64BigEndian(slot.AsSpan(sizeof(ulong)));
                if (offset != EmptyOffset && offset != DeletedOffset)
                {
                    yield return new KeyValuePair<ulong, long>(BinaryPrimitives.ReadUInt64BigEndian(slot), offset);
                }
            }
        }

        public void Dispose()
        {
            _File.Dispose();
        }

        private static ulong ReadField(byte[] header, int field)
        {
            return BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(field, sizeof(ulong)));
        }

        private static void WriteField(byte[] header, int field, ulong value)
        {
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(field, sizeof(ulong)), value);
        }

        private void InsertAt(long slot, ulong hash, long offset)
        {
            if (slot < 0)
            {
                throw new InvalidOperationException("The durable filehandle index is full.");
            }

            if (ReadSlotOffset(slot) == DeletedOffset)
            {
                Tombstones--;
            }

            WriteSlot(slot, hash, offset);
            Used++;
        }

        private long FindSlot(ulong hash, Func<long, bool> matches, out long free)
        {
            free = -1;
            long mask = Capacity - 1;
            long start = (long)(hash & (ulong)mask);
            byte[] buffer = new byte[SlotBytes];
            for (long probe = 0; probe < Capacity; probe++)
            {
                long slot = (start + probe) & mask;
                RandomAccess.Read(_File, buffer, HeaderBytes + (slot * SlotBytes));
                ulong slotHash = BinaryPrimitives.ReadUInt64BigEndian(buffer);
                long offset = (long)BinaryPrimitives.ReadUInt64BigEndian(buffer.AsSpan(sizeof(ulong)));
                if (offset == EmptyOffset)
                {
                    if (free < 0)
                    {
                        free = slot;
                    }

                    return -1;
                }

                if (offset == DeletedOffset)
                {
                    if (free < 0)
                    {
                        free = slot;
                    }

                    continue;
                }

                if (slotHash == hash && matches(offset))
                {
                    return slot;
                }
            }

            return -1;
        }

        private long ReadSlotOffset(long slot)
        {
            byte[] buffer = new byte[sizeof(ulong)];
            RandomAccess.Read(_File, buffer, HeaderBytes + (slot * SlotBytes) + sizeof(ulong));
            return (long)BinaryPrimitives.ReadUInt64BigEndian(buffer);
        }

        private void WriteSlot(long slot, ulong hash, long offset)
        {
            byte[] buffer = new byte[SlotBytes];
            BinaryPrimitives.WriteUInt64BigEndian(buffer, hash);
            BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(sizeof(ulong)), (ulong)offset);
            RandomAccess.Write(_File, buffer, HeaderBytes + (slot * SlotBytes));
        }
    }
}
