namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.IO;

    /// <summary>
    /// Space and file-slot figures for the file system that holds a path, as reported by the space_* and files_* attributes.
    /// </summary>
    internal sealed class Nfs41SpaceInfo
    {
        private const ulong BytesPerFileSlot = 4096UL;

        internal Nfs41SpaceInfo(ulong totalBytes, ulong freeBytes)
        {
            TotalBytes = totalBytes;
            FreeBytes = freeBytes;
        }

        internal ulong TotalBytes { get; }

        internal ulong FreeBytes { get; }

        internal ulong AvailableBytes => FreeBytes;

        internal ulong UsedBytes => TotalBytes >= FreeBytes ? TotalBytes - FreeBytes : 0UL;

        internal ulong TotalFileSlots => TotalBytes / BytesPerFileSlot;

        internal ulong FreeFileSlots => FreeBytes / BytesPerFileSlot;

        internal ulong AvailableFileSlots => FreeFileSlots;

        internal static Nfs41SpaceInfo ForPath(string sourcePath)
        {
            try
            {
                string? pathRoot = Path.GetPathRoot(sourcePath);
                if (string.IsNullOrWhiteSpace(pathRoot))
                {
                    return new Nfs41SpaceInfo(0UL, 0UL);
                }

                DriveInfo driveInfo = new DriveInfo(pathRoot);
                if (!driveInfo.IsReady)
                {
                    return new Nfs41SpaceInfo(0UL, 0UL);
                }

                return new Nfs41SpaceInfo(
                    (ulong)Math.Max(0L, driveInfo.TotalSize),
                    (ulong)Math.Max(0L, driveInfo.AvailableFreeSpace));
            }
            catch (IOException)
            {
                return new Nfs41SpaceInfo(0UL, 0UL);
            }
            catch (UnauthorizedAccessException)
            {
                return new Nfs41SpaceInfo(0UL, 0UL);
            }
            catch (ArgumentException)
            {
                return new Nfs41SpaceInfo(0UL, 0UL);
            }
        }
    }
}
