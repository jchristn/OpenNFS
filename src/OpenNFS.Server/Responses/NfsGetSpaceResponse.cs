namespace OpenNFS.Server.Responses
{
    using System;

    /// <summary>
    /// The size and the free space of the storage behind an object.
    /// </summary>
    /// <remarks>For storage without a limit, report a large number rather than <see cref="ulong.MaxValue"/>: client tools add to it.</remarks>
    public sealed class NfsGetSpaceResponse
    {
        /// <summary>Gets the total size in bytes.</summary>
        public ulong TotalBytes { get; init; }

        /// <summary>Gets the free space in bytes.</summary>
        public ulong FreeBytes { get; init; }

        /// <summary>Gets the space in bytes the caller may still use, which a quota can make less than <see cref="FreeBytes"/>.</summary>
        public ulong AvailableBytes { get; init; }

        /// <summary>Gets the number of objects the storage can hold, or 0 when there is no such number.</summary>
        public ulong TotalFiles { get; init; }

        /// <summary>Gets the number of objects that can still be created, or 0 when there is no such number.</summary>
        public ulong FreeFiles { get; init; }

        /// <summary>Gets the number of objects the caller may still create, or 0 when there is no such number.</summary>
        public ulong AvailableFiles { get; init; }

        /// <summary>
        /// Gets how long the client may expect the answer to stay the same, in whole seconds (NFSv3 <c>invarsec</c>). Default zero:
        /// it can change at any time.
        /// </summary>
        public TimeSpan Unchanged { get; init; }
    }
}
