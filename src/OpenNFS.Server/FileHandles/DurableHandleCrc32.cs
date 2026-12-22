namespace OpenNFS.Server.FileHandles
{
    using System;

    /// <summary>
    /// CRC-32 (IEEE 802.3, reflected) over durable filehandle log records, to detect a torn or corrupted tail.
    /// </summary>
    internal static class DurableHandleCrc32
    {
        private const uint ReflectedPolynomial = 0xEDB88320U;
        private const uint InitialValue = 0xFFFFFFFFU;
        private const int TableSize = 256;
        private const int BitsPerByte = 8;

        private static readonly uint[] _Table = CreateTable();

        internal static uint Compute(ReadOnlySpan<byte> data)
        {
            uint crc = InitialValue;
            for (int index = 0; index < data.Length; index++)
            {
                crc = _Table[(crc ^ data[index]) & 0xFFU] ^ (crc >> BitsPerByte);
            }

            return crc ^ InitialValue;
        }

        private static uint[] CreateTable()
        {
            uint[] table = new uint[TableSize];
            for (uint entry = 0; entry < TableSize; entry++)
            {
                uint value = entry;
                for (int bit = 0; bit < BitsPerByte; bit++)
                {
                    value = (value & 1U) != 0 ? ReflectedPolynomial ^ (value >> 1) : value >> 1;
                }

                table[entry] = value;
            }

            return table;
        }
    }
}
