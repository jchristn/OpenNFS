namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.IO;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Space and file-slot figures for the file system that holds a path, as reported by the space_* and files_* attributes.
    /// </summary>
    internal sealed class Nfs41SpaceInfo
    {
        private const ulong BytesPerFileSlot = 4096UL;

        private readonly NfsGetSpaceResponse? _Host;

        internal Nfs41SpaceInfo(ulong totalBytes, ulong freeBytes)
        {
            TotalBytes = totalBytes;
            FreeBytes = freeBytes;
        }

        internal Nfs41SpaceInfo(NfsGetSpaceResponse host)
        {
            TotalBytes = host.TotalBytes;
            FreeBytes = host.FreeBytes;
            _Host = host;
        }

        internal ulong TotalBytes { get; }

        internal ulong FreeBytes { get; }

        internal ulong AvailableBytes => _Host?.AvailableBytes ?? FreeBytes;

        internal ulong UsedBytes => TotalBytes >= FreeBytes ? TotalBytes - FreeBytes : 0UL;

        internal ulong TotalFileSlots => _Host?.TotalFiles ?? TotalBytes / BytesPerFileSlot;

        internal ulong FreeFileSlots => _Host?.FreeFiles ?? FreeBytes / BytesPerFileSlot;

        internal ulong AvailableFileSlots => _Host?.AvailableFiles ?? FreeFileSlots;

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
