namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using Microsoft.Win32.SafeHandles;

    /// <summary>
    /// The append-only record log of the durable filehandle store: the source of truth. Each record is framed by its
    /// payload length and a CRC-32 and is flushed to stable storage before the handle it records is handed out, so a
    /// crash loses no handle a client holds; a torn tail is cut off when the log is opened.
    /// </summary>
    internal sealed class DurableHandleLog : IDisposable
    {
        internal const int HeaderBytes = 16;

        private const int FrameBytes = 8;
        private const int MagicBytes = 8;
        private const int MaximumPayloadBytes = 1024 * 1024;
        private static readonly byte[] _Magic = Encoding.ASCII.GetBytes("ONFSLOG1");

        private readonly SafeFileHandle _File;

        private DurableHandleLog(SafeFileHandle file, ulong logId, long length)
        {
            _File = file;
            LogId = logId;
            Length = length;
        }

        internal ulong LogId { get; }

        internal long Length { get; private set; }

        internal static DurableHandleLog Create(string path)
        {
            SafeFileHandle file = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            byte[] header = new byte[HeaderBytes];
            _Magic.CopyTo(header, 0);
            ulong logId = BinaryPrimitives.ReadUInt64BigEndian(RandomNumberGenerator.GetBytes(sizeof(ulong)));
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(MagicBytes), logId);
            RandomAccess.Write(file, header, 0);
            RandomAccess.FlushToDisk(file);
            return new DurableHandleLog(file, logId, HeaderBytes);
        }

        internal static DurableHandleLog Open(string path)
        {
            SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            byte[] header = new byte[HeaderBytes];
            if (RandomAccess.GetLength(file) < HeaderBytes || RandomAccess.Read(file, header, 0) != HeaderBytes || !header.AsSpan(0, MagicBytes).SequenceEqual(_Magic))
            {
                file.Dispose();
                throw new InvalidDataException("The durable filehandle log '" + path + "' does not start with a valid header.");
            }

            ulong logId = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(MagicBytes));
            return new DurableHandleLog(file, logId, RandomAccess.GetLength(file));
        }

        internal List<long> Append(IReadOnlyList<DurableHandleRecord> records)
        {
            ArgumentNullException.ThrowIfNull(records);
            List<long> offsets = new List<long>(records.Count);
            List<byte[]> payloads = new List<byte[]>(records.Count);
            int total = 0;
            for (int index = 0; index < records.Count; index++)
            {
                byte[] payload = records[index].Encode();
                payloads.Add(payload);
                total += FrameBytes + payload.Length;
            }

            byte[] buffer = new byte[total];
            int position = 0;
            for (int index = 0; index < payloads.Count; index++)
            {
                byte[] payload = payloads[index];
                offsets.Add(Length + position);
                BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(position), (uint)payload.Length);
                BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(position + sizeof(uint)), DurableHandleCrc32.Compute(payload));
                payload.CopyTo(buffer, position + FrameBytes);
                position += FrameBytes + payload.Length;
            }

            RandomAccess.Write(_File, buffer, Length);
            RandomAccess.FlushToDisk(_File);
            Length += total;
            return offsets;
        }

        internal DurableHandleRecord Read(long offset)
        {
            DurableHandleRecord? record = TryRead(offset, out _);
            if (record is null)
            {
                throw new InvalidDataException("The durable filehandle log has no valid record at offset " + offset + ".");
            }

            return record;
        }

        /// <summary>
        /// Reads every valid record from the first one on, stops at the first torn or corrupt frame, and cuts the log
        /// there.
        /// </summary>
        internal IEnumerable<KeyValuePair<long, DurableHandleRecord>> ScanAndRepair()
        {
            long offset = HeaderBytes;
            while (offset < Length)
            {
                DurableHandleRecord? record = TryRead(offset, out long next);
                if (record is null)
                {
                    RandomAccess.SetLength(_File, offset);
                    RandomAccess.FlushToDisk(_File);
                    Length = offset;
                    yield break;
                }

                yield return new KeyValuePair<long, DurableHandleRecord>(offset, record);
                offset = next;
            }
        }

        public void Dispose()
        {
            _File.Dispose();
        }

        private DurableHandleRecord? TryRead(long offset, out long next)
        {
            next = offset;
            if (offset < HeaderBytes || Length - offset < FrameBytes)
            {
                return null;
            }

            byte[] frame = new byte[FrameBytes];
            if (RandomAccess.Read(_File, frame, offset) != FrameBytes)
            {
                return null;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(frame);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(sizeof(uint)));
            if (length == 0 || length > MaximumPayloadBytes || Length - offset - FrameBytes < length)
            {
                return null;
            }

            byte[] payload = new byte[length];
            if (RandomAccess.Read(_File, payload, offset + FrameBytes) != length || DurableHandleCrc32.Compute(payload) != crc)
            {
                return null;
            }

            try
            {
                DurableHandleRecord record = DurableHandleRecord.Decode(payload);
                next = offset + FrameBytes + length;
                return record;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
    }
}
