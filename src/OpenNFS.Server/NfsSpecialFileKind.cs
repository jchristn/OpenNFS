namespace OpenNFS.Server
{
    /// <summary>
    /// Describes the kind of a special file: an object that is neither a regular file, a directory nor a symbolic link.
    /// A host reports one through <see cref="NfsPathInfo.SpecialFileKind"/> on a path whose kind is <see cref="NfsPathKind.Other"/>.
    /// </summary>
    public enum NfsSpecialFileKind
    {
        /// <summary>
        /// A named pipe (NFSv4 <c>NF4FIFO</c>, NFSv3 <c>NF3FIFO</c>).
        /// </summary>
        Fifo = 1,

        /// <summary>
        /// A local socket (NFSv4 <c>NF4SOCK</c>, NFSv3 <c>NF3SOCK</c>).
        /// </summary>
        Socket = 2,

        /// <summary>
        /// A character device (NFSv4 <c>NF4CHR</c>, NFSv3 <c>NF3CHR</c>).
        /// </summary>
        CharacterDevice = 3,

        /// <summary>
        /// A block device (NFSv4 <c>NF4BLK</c>, NFSv3 <c>NF3BLK</c>).
        /// </summary>
        BlockDevice = 4,
    }
}
